// SPDX-License-Identifier: GPL-2.0-or-later
using System.Diagnostics;
using Arkyn.Core.Contrato;
using Arkyn.Core.Contrato.Pipe;
using Arkyn.Core.Contrato.Ponte;
using Arkyn.Core.Identificacao;
using Arkyn.Core.Slots;
using Arkyn.Runner.Diagnostico;
using Arkyn.Runner.Libretro;
using Arkyn.Runner.Painel;
using Arkyn.Runner.Saves;

namespace Arkyn.Runner.Pipe;

/// <summary>
/// Runner em modo de teste (T-021): o mesmo pipe, os mesmos comandos (<see cref="TratadorComandos"/>) e os mesmos
/// slots no disco, sem núcleo, sem SDL e sem janela, para testar o Shell ↔ Runner de ponta a ponta em qualquer
/// máquina. O "jogo" é um contador que anda a cada volta; o estado salvo é o contador.
/// <c>--congelar S</c> para tudo depois de S segundos sem sair (o batimento some), como um laço travado: é o Runner de
/// teste do <c>travou</c> (§7.2) e da saída de segurança (T-063).
/// <c>--painel-aos S</c> abre o painel S segundos depois do começo e de cada volta (<c>retomar</c> ou <c>carregar</c>
/// que deu certo), com o quadro em <c>tmp\quadro-N.png</c> e os slots do disco: é o botão do painel dos testes do
/// Shell (T-023). Com o painel aberto, o contador para.
/// <c>reiniciar</c> (v3) zera o contador (o <c>retro_reset</c> do falso) e retoma; os slots gravam <c>tempoS</c> =
/// <c>jogo.tempoS</c> do pedido + segundos desde o começo, como no laço de verdade.
/// <c>--sair-aos S</c> (v7) sai sozinho S segundos depois do começo, sem comando do Shell: grava o auto e emite
/// <c>fim</c> <c>saiu</c>, como o atalho Sair do jogo do laço de verdade.
/// (v12, T-194) Com <c>abertura</c> no pedido, manda <c>carregado</c> e espera o <c>mostrar</c> (com batimento), como o
/// laço de verdade: <c>sair</c> antes dele sai sem gravar nada (nem o auto) e com o <c>fim</c> sem quadro; o <c>pronto</c>
/// só sai depois do <c>mostrar</c>. Na saída depois do jogo, o <c>fim</c> leva o último quadro (<c>tmp\quadro-N.png</c>)
/// e a <see cref="AreaFalsa"/>.
/// (v9, T-117) Com um <c>.m3u</c> no <c>jogo.caminho</c>, o falso tem um disco por linha: o <c>painel</c> leva os
/// <c>discos</c>, o comando <c>disco</c> troca e retoma, e os slots gravam e restauram o disco, como no laço de verdade.
/// </summary>
internal static class ModoTestePipe
{
    public const string NomeNucleo = "Teste";
    public const string VersaoNucleo = "1";

    /// <summary>(v12) O falso não tem janela: a <c>area</c> do <c>painel</c> é a de um 4:3 numa tela de 1920×1080.</summary>
    public static readonly Area AreaFalsa = new(240, 0, 1440, 1080);

    public static int Rodar(PedidoJogo p, string nomePipe, double congelarS, double painelAosS = 0, double sairAosS = 0)
    {
        CanalPipe canal;
        try
        {
            canal = CanalPipe.Conectar(nomePipe, TimeSpan.FromSeconds(5));
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException)
        {
            Log.Erro($"Pipe {nomePipe}: {ex.Message}");
            return 1;
        }
        Log.Info($"Modo de teste do pipe: {nomePipe} conectado (Shell pid {canal.PidShell}); jogo {p.Jogo.Id} ({p.Jogo.Sistema}, {p.Jogo.Chave}).");
        // O evento do Chegou é criado antes e descartado depois do canal (B-004: descartado antes, a thread do pipe
        // chamava Set num handle fechado e o processo caía na saída).
        using var acordar = new AutoResetEvent(false);
        using (canal)
        using (var gravador = new GravadorSaves())
        {
            var fonte = new FonteEstadoTeste();
            var repositorio = new RepositorioSlots(p.Pastas.Saves, p.Recursos.Slots, new IdentidadeNucleo(NomeNucleo, VersaoNucleo, p.Jogo.Sistema));
            var relogio = new Stopwatch();
            var discos = DiscosJogo.Criar(DiscosTeste.Do(p.Jogo.Caminho), p.Jogo.Caminho);
            var slots = new SlotsJogo(repositorio, gravador, fonte, () => p.Jogo.TempoS + (long)relogio.Elapsed.TotalSeconds, discos);
            var tratador = new TratadorComandos(canal.Enviar, slots, p.Recursos.Velocidades, Laco.OpcoesJogo.VelocidadeInicial(p.Recursos.Velocidades), discos);
            canal.Chegou = () => acordar.Set();

            if (p.CarregarAuto && repositorio.Quantidade > 0 && repositorio.Ler(NumeroSlot.Auto) is not null && slots.Carregar(NumeroSlot.Auto) is not null)
            {
                return (int)CodigoSaidaRunner.SaveIncompativel;
            }

            if (p.Abertura is not null && !EsperarMostrar(canal, acordar, p.Pastas.Tmp, congelarS))
            {
                canal.Enviar(new RunnerFim(0, MotivoEncerramento.Saiu)); // nada gravado: o jogo não começou
                return (int)CodigoSaidaRunner.Ok;
            }
            relogio.Start();
            canal.Enviar(new RunnerPronto(0, $"{NomeNucleo} {VersaoNucleo}"));
            var proximoBatimento = 2.0;
            var rodando = true;
            var painelAberto = false;
            var proximoPainel = painelAosS;
            var quadros = 0;
            while (rodando)
            {
                if (congelarS > 0 && relogio.Elapsed.TotalSeconds >= congelarS)
                {
                    Log.Aviso($"Modo de teste: laço congelado aos {congelarS:0.#} s (sem batimento daqui em diante).");
                    Thread.Sleep(Timeout.Infinite);
                }
                if (!painelAberto)
                {
                    fonte.Avancar();
                }
                if (sairAosS > 0 && !painelAberto && relogio.Elapsed.TotalSeconds >= sairAosS)
                {
                    Log.Info($"Modo de teste: saindo sozinho aos {sairAosS:0.#} s (atalho Sair do jogo).");
                    Painel.Foco.PermitirPrimeiroPlano(canal.PidShell);
                    break;
                }
                if (painelAosS > 0 && !painelAberto && relogio.Elapsed.TotalSeconds >= proximoPainel)
                {
                    painelAberto = true;
                    var nome = $"quadro-{++quadros}.png";
                    Directory.CreateDirectory(p.Pastas.Tmp);
                    File.WriteAllBytes(Path.Combine(p.Pastas.Tmp, nome), fonte.CapturarPng()());
                    canal.Enviar(new RunnerPainel(nome, AreaFalsa, repositorio.ParaContrato(RepositorioSlots.UrlBase(p.Jogo.Sistema, p.Jogo.Chave)), tratador.Velocidade,
                        discos?.ParaContrato()));
                    Log.Info($"Modo de teste: painel aberto ({nome}).");
                }
                while (canal.TentarLer(out var comando))
                {
                    if (comando is ShellImagem imagem && painelAberto)
                    {
                        // v12 (T-197): o quadro falso de novo e a área que o Runner daria a um quadro de 256x224 em 1920x1080.
                        var nomeImagem = $"quadro-{++quadros}.png";
                        File.WriteAllBytes(Path.Combine(p.Pastas.Tmp, nomeImagem), fonte.CapturarPng()());
                        var area = Video.AreaJogo.ParaArea(Video.AreaJogo.Calcular(1920, 1080, 256, 224, 4f / 3, imagem.Ajustes));
                        canal.Enviar(new RunnerQuadro(nomeImagem, area));
                        Log.Info($"Modo de teste: imagem → {nomeImagem} ({area.X},{area.Y} {area.Largura}x{area.Altura}).");
                        continue;
                    }
                    var acao = tratador.Tratar(comando);
                    Log.Info($"Modo de teste: {comando.GetType().Name} → {acao}.");
                    if (acao == AcaoLaco.Reiniciar)
                    {
                        Log.Info($"Modo de teste: reiniciado (contador {fonte.Contador} → 0).");
                        fonte.Reiniciar();
                        acao = AcaoLaco.Retomar;
                    }
                    rodando &= acao != AcaoLaco.Sair;
                    if (acao == AcaoLaco.Retomar && painelAberto)
                    {
                        painelAberto = false;
                        proximoPainel = relogio.Elapsed.TotalSeconds + painelAosS;
                    }
                }
                if (canal.Fechado)
                {
                    Log.Aviso("O Shell fechou o pipe: saindo.");
                    rodando = false;
                }
                if (relogio.Elapsed.TotalSeconds >= proximoBatimento)
                {
                    canal.Enviar(new RunnerBatimento((long)relogio.Elapsed.TotalSeconds));
                    proximoBatimento += 2.0;
                }
                if (rodando)
                {
                    acordar.WaitOne(50);
                }
            }

            if (repositorio.Quantidade > 0)
            {
                _ = slots.SalvarAuto();
            }
            if (!gravador.Esvaziar(TimeSpan.FromSeconds(5)))
            {
                Log.Erro("O auto-save não terminou de gravar em 5 s.");
            }
            // v12: o último quadro e a área no fim, para a saída "Janela" da UI.
            var ultimo = $"quadro-{++quadros}.png";
            Directory.CreateDirectory(p.Pastas.Tmp);
            File.WriteAllBytes(Path.Combine(p.Pastas.Tmp, ultimo), fonte.CapturarPng()());
            canal.Enviar(new RunnerFim((long)relogio.Elapsed.TotalSeconds, MotivoEncerramento.Saiu, ultimo, AreaFalsa));
        }
        return (int)CodigoSaidaRunner.Ok;
    }

    /// <summary>(v12) <c>carregado</c> e a espera do <c>mostrar</c>. Falso = <c>sair</c> (ou o pipe fechou) antes dele.</summary>
    private static bool EsperarMostrar(CanalPipe canal, AutoResetEvent acordar, string pastaTmp, double congelarS)
    {
        canal.Enviar(new RunnerCarregado());
        Log.Info("Modo de teste: carregado; esperando o mostrar.");
        var espera = Stopwatch.StartNew();
        var proximoBatimento = 2.0;
        while (true)
        {
            if (congelarS > 0 && espera.Elapsed.TotalSeconds >= congelarS)
            {
                Log.Aviso($"Modo de teste: congelado aos {congelarS:0.#} s, antes do mostrar.");
                Thread.Sleep(Timeout.Infinite);
            }
            while (canal.TentarLer(out var comando))
            {
                switch (Laco.AberturaJogo.Classificar(comando))
                {
                    case Laco.ComandoAntesDeMostrar.Mostrar:
                        var imagem = ((ShellMostrar)comando).Imagem;
                        Log.Info(imagem is null
                            ? "Modo de teste: mostrar sem imagem (fusão do preto)."
                            : $"Modo de teste: mostrar com {imagem} ({(Video.ImagemAbertura.NomeValido(imagem) && File.Exists(Path.Combine(pastaTmp, imagem)) ? "no tmp" : "ausente ou recusada: fusão do preto")}).");
                        return true;
                    case Laco.ComandoAntesDeMostrar.Sair:
                        Log.Info("Modo de teste: sair antes do mostrar; nada gravado.");
                        return false;
                    default:
                        Log.Erro($"Modo de teste: comando {comando.GetType().Name} antes do mostrar: ignorado (§7.2 v12).");
                        break;
                }
            }
            if (canal.Fechado)
            {
                Log.Aviso("O Shell fechou o pipe antes do mostrar: saindo sem gravar.");
                return false;
            }
            if (espera.Elapsed.TotalSeconds >= proximoBatimento)
            {
                canal.Enviar(new RunnerBatimento(0));
                proximoBatimento += 2.0;
            }
            acordar.WaitOne(50);
        }
    }

    /// <summary>Os discos do falso: um por linha do <c>.m3u</c>, começando no primeiro (como o núcleo de verdade).</summary>
    private sealed class DiscosTeste(int total) : IControleDiscos
    {
        public int Total => total;

        public int Atual { get; private set; }

        /// <summary>Nulo fora de um <c>.m3u</c> (ou com ele ilegível): o jogo falso é de um disco só.</summary>
        public static DiscosTeste? Do(string caminho)
        {
            if (!Path.GetExtension(caminho).Equals(".m3u", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
            try
            {
                return new DiscosTeste(ListasDeDisco.LerM3u(caminho).Count);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Aviso($"Modo de teste: .m3u ilegível ({ex.Message}); um disco só.");
                return null;
            }
        }

        public bool Trocar(int indice)
        {
            Atual = indice;
            return true;
        }

        public string? Rotulo(int indice) => null;
    }

    /// <summary>Estado = 8 bytes do contador; quadro = 2×2 pixels com a cor do contador.</summary>
    private sealed class FonteEstadoTeste : IFonteEstado
    {
        private long _contador;

        public long Contador => _contador;

        public void Avancar() => _contador++;

        /// <summary>O <c>retro_reset</c> do falso: o jogo volta ao começo.</summary>
        public void Reiniciar() => _contador = 0;

        public byte[]? Serializar() => BitConverter.GetBytes(_contador);

        public bool Desserializar(ReadOnlySpan<byte> estado)
        {
            if (estado.Length != sizeof(long))
            {
                return false;
            }
            _contador = BitConverter.ToInt64(estado);
            return true;
        }

        public Func<byte[]> CapturarPng()
        {
            var cor = (byte)_contador;
            byte[] quadro = [cor, cor, cor, 0, cor, cor, cor, 0, cor, cor, cor, 0, cor, cor, cor, 0];
            return () => QuadroPng.Codificar(quadro, 2, 2, FormatoPixel.Xrgb8888);
        }
    }
}
