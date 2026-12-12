// SPDX-License-Identifier: GPL-2.0-or-later
using System.Runtime.InteropServices;
using System.Text;
using Arkyn.Core.Contrato.Ponte;
using Arkyn.Runner.Diagnostico;
using Arkyn.Runner.Libretro;

namespace Arkyn.Runner.Conquistas;

internal sealed unsafe class SessaoConquistas : IDisposable
{
    private readonly Rcheevos.LerMemoria _ler;
    private readonly Rcheevos.Solicitar _solicitar;
    private readonly Rcheevos.Conclusao _login, _carregou;
    private readonly Rcheevos.ReceberEvento _evento;
    private readonly Rcheevos.MemoriaNucleo _memoria;
    private readonly List<PedidoPendente> _pendentes = [];
    private readonly Nucleo _nucleo;
    private readonly TransporteConquistas _transporte;
    private readonly Action<string> _avisar;
    private readonly string _arquivo;
    private readonly uint _console;
    private readonly Task<string?> _hash;
    private Rcheevos.Descritor[]? _mapa;
    private Rcheevos.Regioes _regioes;
    private nint _cliente;
    private bool _conectada, _carregando, _pronta;
    private string? _hashCarregado;

    internal SessaoConquistas(Nucleo nucleo, uint console, string arquivo, TransporteConquistas transporte, Action<string> avisar)
    {
        _nucleo = nucleo;
        _console = console;
        _arquivo = arquivo;
        _transporte = transporte;
        _avisar = avisar;
        _ler = Ler;
        _memoria = nucleo.MemoriaParaConquistas;
        _solicitar = Solicitar;
        _login = LoginConcluido;
        _carregou = JogoIdentificado;
        _evento = Evento;
        _cliente = Rcheevos.rc_client_create(_ler, _solicitar);
        if (_cliente == 0) throw new InvalidOperationException("Falha ao criar rc_client.");
        Rcheevos.rc_client_set_hardcore_enabled(_cliente, 0);
        Rcheevos.rc_client_set_allow_background_memory_reads(_cliente, 0);
        Rcheevos.rc_client_set_event_handler(_cliente, _evento);
        var caminho = nucleo.CaminhoJogo;
        var dados = nucleo.DadosRom;
        _hash = Task.Run(() => CalcularHash(console, caminho, dados));
    }

    public static SessaoConquistas? Iniciar(Nucleo nucleo, SistemaId? sistema, Action<string> avisar)
    {
        var usuario = TomarVariavel(CacheConquistas.AmbienteUsuario);
        var token = TomarVariavel(CacheConquistas.AmbienteToken);
        var arquivo = TomarVariavel(CacheConquistas.AmbienteCache);
        var console = Console(sistema, nucleo.CaminhoJogo);
        if (console == 0 || nucleo.AceitaConquistas == false ||
            string.IsNullOrWhiteSpace(usuario) || string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(arquivo))
            return null;
        try
        {
            var sessao = new SessaoConquistas(nucleo, console, arquivo, new TransporteConquistas(usuario, token, arquivo), avisar);
            return sessao;
        }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException or InvalidOperationException)
        {
            Log.Aviso($"RetroAchievements indisponível ({ex.GetType().Name}).");
            return null;
        }
    }

    private static string? TomarVariavel(string nome)
    {
        var valor = Environment.GetEnvironmentVariable(nome);
        Environment.SetEnvironmentVariable(nome, null);
        return valor;
    }

    internal static uint Console(SistemaId? sistema, string caminho) => sistema switch
    {
        SistemaId.Md => 1,
        SistemaId.N64 => 2,
        SistemaId.Snes => 3,
        SistemaId.Gb when Path.GetExtension(caminho).Equals(".gbc", StringComparison.OrdinalIgnoreCase) => 6,
        SistemaId.Gb => 4,
        SistemaId.Gba => 5,
        SistemaId.Nes => 7,
        SistemaId.Segacd => 9,
        SistemaId.Sms => 11,
        SistemaId.Ps1 => 12,
        SistemaId.Gg => 15,
        SistemaId.A2600 => 25,
        SistemaId.Arcade => 27,
        SistemaId.Psp => 41,
        SistemaId.A5200 => 50,
        _ => 0,
    };

    internal static string? CalcularHash(uint console, string caminho, byte[]? dados)
    {
        var hash = stackalloc byte[33];
        int resultado;
        if (dados is not null && console != 27)
        {
            fixed (byte* bytes = dados)
                resultado = Rcheevos.rc_hash_generate_from_buffer(hash, console, bytes, (nuint)dados.Length);
        }
        else
        {
            Rcheevos.rc_hash_init_default_cdreader();
            resultado = Rcheevos.rc_hash_generate_from_file(hash, console, caminho);
        }
        return resultado == 1 ? Encoding.ASCII.GetString(new ReadOnlySpan<byte>(hash, 32)) : null;
    }

    public void Atualizar()
    {
        if (!_carregando && _hash.IsCompleted)
        {
            _carregando = true;
            if (_hash.IsCompletedSuccessfully && _hash.Result is { } hash)
            {
                _hashCarregado = hash;
                Rcheevos.rc_client_begin_login_with_token(_cliente, _transporte.Usuario, _transporte.Token, _login, 0);
            }
            else
            {
                _ = _hash.Exception;
                Log.Info("RetroAchievements: hash indisponível para esta ROM.");
            }
        }
        for (var i = _pendentes.Count - 1; i >= 0; i--)
        {
            var pedido = _pendentes[i];
            if (!pedido.Tarefa.IsCompletedSuccessfully) continue;
            _pendentes.RemoveAt(i);
            pedido.Entregar(pedido.Tarefa.Result);
        }
        if (_conectada) Rcheevos.rc_client_idle(_cliente);
    }

    public void Quadro()
    {
        if (_pronta) Rcheevos.rc_client_do_frame(_cliente);
    }

    public void InterromperProgresso()
    {
        if (_pronta) Rcheevos.rc_client_reset(_cliente);
        _mapa = null;
    }

    private uint Ler(uint endereco, byte* destino, uint tamanho, nint cliente)
    {
        var mapa = _nucleo.MapaMemoria;
        fixed (Rcheevos.Regioes* regioes = &_regioes)
        {
            if (!ReferenceEquals(mapa, _mapa))
            {
                fixed (Rcheevos.Descritor* descritores = mapa)
                {
                    var entrada = new Rcheevos.Mapa { Regioes = descritores, Quantidade = (uint)mapa.Length };
                    Rcheevos.rc_libretro_memory_init(regioes, &entrada, _memoria, _console);
                }
                if (regioes->Total > 0) _mapa = mapa;
            }
            return Rcheevos.rc_libretro_memory_read(regioes, endereco, destino, tamanho);
        }
    }

    private void Solicitar(Rcheevos.PedidoHttp* pedido, delegate* unmanaged[Cdecl]<Rcheevos.RespostaHttp*, nint, void> callback, nint dados, nint cliente)
    {
        var url = Marshal.PtrToStringUTF8(pedido->Url);
        var corpo = Marshal.PtrToStringUTF8(pedido->Dados);
        var tipo = Marshal.PtrToStringUTF8(pedido->Tipo);
        _pendentes.Add(new PedidoPendente(callback, dados, _transporte.EnviarAsync(url, corpo, tipo)));
    }

    private void LoginConcluido(int resultado, nint erro, nint cliente, nint dados)
    {
        if (resultado != 0 || _hashCarregado is null)
        {
            Log.Info($"RetroAchievements: sessão indisponível (código {resultado}).");
            return;
        }
        _conectada = true;
        _transporte.Reenviar();
        Rcheevos.rc_client_begin_load_game(cliente, _hashCarregado, _carregou, 0);
    }

    private void JogoIdentificado(int resultado, nint erro, nint cliente, nint dados)
    {
        if (resultado != 0)
        {
            Log.Info($"RetroAchievements: jogo indisponível (código {resultado}).");
            return;
        }
        _pronta = true;
        GuardarProgresso();
    }

    private void Evento(Rcheevos.Evento* evento, nint cliente)
    {
        const uint desbloqueio = 1;
        if (evento->Tipo != desbloqueio || evento->Conquista == null) return;
        var nome = Marshal.PtrToStringUTF8(evento->Conquista->Titulo) ?? "RetroAchievements";
        _avisar(nome);
        GuardarProgresso();
    }

    private void GuardarProgresso()
    {
        if (_hashCarregado is not { } hash) return;
        const int oficiais = 1;
        var lista = Rcheevos.rc_client_create_achievement_list(_cliente, oficiais, 0);
        if (lista == null) return;
        try
        {
            var anterior = CacheConquistas.Ler(_arquivo);
            var jaDesbloqueadas = anterior?.Hash == hash
                ? anterior.Itens.Where(item => item.Desbloqueada).Select(item => item.Id).ToHashSet()
                : null;
            var itens = new List<ConquistaJogo>();
            for (var i = 0u; i < lista->Quantidade; i++)
            {
                var grupo = lista->Grupos + i;
                for (var j = 0u; j < grupo->Quantidade; j++)
                {
                    var item = grupo->Conquistas[j];
                    itens.Add(new(item->Id, Marshal.PtrToStringUTF8(item->Titulo) ?? "",
                        Marshal.PtrToStringUTF8(item->Descricao) ?? "", item->Pontos,
                        item->Desbloqueada != 0 || jaDesbloqueadas?.Contains(item->Id) == true));
                }
            }
            CacheConquistas.Gravar(_arquivo, new(hash, itens.OrderBy(i => i.Id).ToArray()));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Aviso("RetroAchievements: progresso local indisponível para gravação.");
        }
        finally
        {
            Rcheevos.rc_client_destroy_achievement_list(lista);
        }
    }

    public void Dispose()
    {
        if (_cliente == 0) return;
        Rcheevos.rc_client_destroy(_cliente);
        _cliente = 0;
        _transporte.Dispose();
        _pendentes.Clear();
    }

    private sealed class PedidoPendente(delegate* unmanaged[Cdecl]<Rcheevos.RespostaHttp*, nint, void> callback,
        nint dados, Task<RespostaConquistas> tarefa)
    {
        public Task<RespostaConquistas> Tarefa { get; } = tarefa;

        public void Entregar(RespostaConquistas resposta)
        {
            fixed (byte* corpo = resposta.Corpo)
            {
                var nativa = new Rcheevos.RespostaHttp { Corpo = corpo, Tamanho = (nuint)Math.Max(0, resposta.Corpo.Length - 1), Status = resposta.Status };
                callback(&nativa, dados);
            }
        }
    }
}