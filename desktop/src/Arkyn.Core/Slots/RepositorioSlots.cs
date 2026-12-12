// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Arkyn.Core.Contrato.Ponte;

namespace Arkyn.Core.Slots;

/// <summary>
/// O <c>.json</c> do slot (§4.4): quando, com que núcleo e versão, e de que sistema. <c>TempoS</c> (v3) é o tempo total
/// de jogo na gravação (<c>jogo.tempoS</c> do pedido + segundos jogados); opcional, porque o save antigo não o tem.
/// <c>Disco</c> (contrato v9, O2-E6b) é o índice do disco na gravação, só em jogo de vários discos; o save sem o campo
/// é do disco 0 (<see cref="IndiceDisco"/>). O Runner grava o disco em curso e, ao carregar, põe esse disco antes do
/// <c>retro_unserialize</c> (T-117).
/// </summary>
public sealed record MetadadosSlot(
    DateTimeOffset CriadoEm, string Nucleo, string VersaoNucleo, SistemaId Sistema,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? TempoS = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Disco = null)
{
    /// <summary>O disco do save: o <c>disco</c> do <c>.json</c>, ou 0 quando falta (save de antes da v9 ou de um disco só).</summary>
    [JsonIgnore]
    public int IndiceDisco => Disco ?? 0;
}

/// <summary>O núcleo que está rodando o jogo: grava os metadados e decide se um save é compatível.</summary>
/// <param name="Nome"><c>library_name</c> relatado pelo núcleo (ex.: <c>Snes9x</c>).</param>
/// <param name="Versao"><c>library_version</c> relatado pelo núcleo (ex.: <c>1.63 204ea1c</c>).</param>
public sealed record IdentidadeNucleo(string Nome, string Versao, SistemaId Sistema);

/// <summary>Operação de slot recusada. <see cref="Exception.Message"/> já vem em pt-BR, pronta para a tela.</summary>
public sealed class ErroSlot(CodigoErro codigo, string mensagem, Exception? interna = null) : Exception(mensagem, interna)
{
    public CodigoErro Codigo { get; } = codigo;
}

/// <summary>
/// Slots de um jogo no disco (§4.4): <c>slot-01..10</c> e <c>auto</c>, cada um com o trio <c>.state</c>
/// (<c>retro_serialize</c>), <c>.png</c> (quadro nativo) e <c>.json</c> (<see cref="MetadadosSlot"/>), na pasta
/// <c>Saved Games\Arkyn\&lt;sistema&gt;\&lt;chave&gt;\</c>.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>O trio novo é gravado em arquivos temporários enquanto o slot anterior continua disponível.
/// Depois da gravação, o <c>.json</c> antigo sai primeiro e o novo entra por último. Uma queda durante as trocas
/// pode deixar o slot vazio, evitando que metadados antigos apontem para um estado novo.</item>
/// <item>RN-02: o auto-save só é gravado por <see cref="SalvarAuto"/>, que escreve só os arquivos <c>auto.*</c>;
/// <see cref="Salvar"/> e <see cref="Apagar"/> recusam o <c>auto</c>.</item>
/// <item>RN-13 e RN-01: slot de 1 a <see cref="Quantidade"/> (o <c>recursos.slots</c> do sistema, no máximo 10).</item>
/// <item>RN-07: slot ocupado só é sobrescrito com <c>substituir</c>.</item>
/// <item>Save de outro núcleo, de outra versão do núcleo ou de outro sistema = <c>SAVE_INCOMPATIVEL</c>.</item>
/// </list>
/// Não é thread-safe: o Runner chama tudo da thread de saves (gravações) ou depois de esvaziá-la.
/// </remarks>
public sealed class RepositorioSlots
{
    internal delegate void PrepararArquivo(string temporario, ReadOnlySpan<byte> dados);

    private readonly TimeProvider _relogio;
    private readonly PrepararArquivo _preparar;

    public RepositorioSlots(string pasta, int quantidade, IdentidadeNucleo nucleo, TimeProvider? relogio = null)
        : this(pasta, quantidade, nucleo, relogio, GravacaoAtomica.Preparar) { }

    internal RepositorioSlots(string pasta, int quantidade, IdentidadeNucleo nucleo, TimeProvider? relogio, PrepararArquivo preparar)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(quantidade);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(quantidade, NumeroSlot.Maximo);
        Pasta = Path.GetFullPath(pasta);
        Quantidade = quantidade;
        Nucleo = nucleo;
        _relogio = relogio ?? TimeProvider.System;
        _preparar = preparar;
    }

    public string Pasta { get; }

    /// <summary>Slots numerados do sistema (<c>recursos.slots</c>); 0 = sem slots nem auto-save.</summary>
    public int Quantidade { get; }

    public IdentidadeNucleo Nucleo { get; }

    /// <summary><c>auto</c> ou <c>slot-01</c>..<c>slot-10</c>.</summary>
    public static string NomeBase(NumeroSlot n) =>
        n.EhAuto ? "auto" : "slot-" + n.Valor.ToString("00", CultureInfo.InvariantCulture);

    public string Arquivo(NumeroSlot n, string extensao) => Path.Combine(Pasta, NomeBase(n) + extensao);

    /// <summary>Metadados do slot, ou nulo se ele está vazio (<c>.json</c> ausente ou ilegível).</summary>
    public MetadadosSlot? Ler(NumeroSlot n)
    {
        var json = Arquivo(n, ".json");
        try
        {
            return File.Exists(json) ? JsonSerializer.Deserialize<MetadadosSlot>(File.ReadAllBytes(json), JsonPonte.Opcoes) : null;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>O auto primeiro e depois 1..<see cref="Quantidade"/>, como no painel; vazio se o sistema não tem slots.</summary>
    public IReadOnlyList<(NumeroSlot Numero, MetadadosSlot? Meta)> Listar()
    {
        if (Quantidade == 0)
        {
            return [];
        }
        var lista = new List<(NumeroSlot, MetadadosSlot?)>(Quantidade + 1) { (NumeroSlot.Auto, Ler(NumeroSlot.Auto)) };
        for (var i = NumeroSlot.Minimo; i <= Quantidade; i++)
        {
            lista.Add((NumeroSlot.De(i), Ler(NumeroSlot.De(i))));
        }
        return lista;
    }

    /// <summary>
    /// Os slots no formato do contrato (§7.1 <c>Slot</c>). A miniatura é <c>&lt;base&gt;/slot-03.png?v=&lt;ms&gt;</c>:
    /// o <c>v</c> muda a cada gravação, para a WebView2 não mostrar a miniatura velha do cache.
    /// </summary>
    /// <param name="urlBase">Pasta do jogo no host virtual, ex.: <c>https://saves.arkyn/snes/c-1a2b3c4d</c>.</param>
    public IReadOnlyList<Slot> ParaContrato(string urlBase) =>
        Listar().Select(s => s.Meta is null
            ? new Slot(s.Numero, Vazio: true)
            : new Slot(s.Numero, Vazio: false, s.Meta.CriadoEm,
                $"{urlBase.TrimEnd('/')}/{NomeBase(s.Numero)}.png?v={s.Meta.CriadoEm.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture)}",
                s.Meta.TempoS))
            .ToList();

    /// <summary>URL base das miniaturas de um jogo: <c>https://saves.arkyn/&lt;sistema&gt;/&lt;chave&gt;</c> (§6.2).</summary>
    public static string UrlBase(SistemaId sistema, string chave) =>
        $"https://saves.arkyn/{JsonSerializer.Serialize(sistema, JsonPonte.Opcoes).Trim('"')}/{chave}";

    /// <summary>
    /// Grava um slot numerado (o <c>salvar</c> do pipe). <paramref name="tempoS"/> = tempo total de jogo (v3);
    /// <paramref name="disco"/> (v9) = índice do disco em curso, só em jogo de vários discos.
    /// </summary>
    /// <exception cref="ErroSlot"><c>INVALIDO</c> (auto ou fora dos slots), <c>SLOT_OCUPADO</c>, <c>DISCO_CHEIO</c> ou <c>INTERNO</c>.</exception>
    public MetadadosSlot Salvar(NumeroSlot n, ReadOnlySpan<byte> estado, ReadOnlySpan<byte> png, bool substituir, long? tempoS = null, int? disco = null)
    {
        ExigirNumerado(n, "salvar");
        if (!substituir && Ler(n) is not null)
        {
            throw new ErroSlot(CodigoErro.SlotOcupado, $"O slot {n.Valor} já tem um save. Confirme para substituir.");
        }
        return Gravar(n, estado, png, tempoS, disco);
    }

    /// <summary>Grava o auto-save (saída, suspensão e tela apagando; RN-02). Sempre substitui o auto anterior.</summary>
    /// <exception cref="ErroSlot"><c>INVALIDO</c> (sistema sem slots), <c>DISCO_CHEIO</c> ou <c>INTERNO</c>.</exception>
    public MetadadosSlot SalvarAuto(ReadOnlySpan<byte> estado, ReadOnlySpan<byte> png, long? tempoS = null, int? disco = null)
    {
        if (Quantidade == 0)
        {
            throw new ErroSlot(CodigoErro.Invalido, "Este sistema não tem saves.");
        }
        return Gravar(NumeroSlot.Auto, estado, png, tempoS, disco);
    }

    /// <summary>Lê o <c>.state</c> de um slot que o núcleo atual consegue abrir.</summary>
    /// <exception cref="ErroSlot"><c>INVALIDO</c> (vazio ou fora dos slots) ou <c>SAVE_INCOMPATIVEL</c> (outro núcleo, versão ou sistema; <c>.state</c> danificado).</exception>
    public byte[] Carregar(NumeroSlot n) => CarregarComMetadados(n).Estado;

    /// <summary>
    /// O <c>.state</c> e os metadados lidos juntos: quem carrega precisa do <see cref="MetadadosSlot.IndiceDisco"/> (v9)
    /// para pôr o disco certo antes do <c>retro_unserialize</c>.
    /// </summary>
    /// <exception cref="ErroSlot">Os mesmos de <see cref="Carregar"/>.</exception>
    public (byte[] Estado, MetadadosSlot Meta) CarregarComMetadados(NumeroSlot n)
    {
        ExigirNoIntervalo(n);
        var meta = Ler(n) ?? throw new ErroSlot(CodigoErro.Invalido, $"{Rotulo(n, maiuscula: true)} está vazio.");
        if (meta.Nucleo != Nucleo.Nome || meta.VersaoNucleo != Nucleo.Versao || meta.Sistema != Nucleo.Sistema)
        {
            throw new ErroSlot(CodigoErro.SaveIncompativel,
                $"{Rotulo(n, maiuscula: true)} foi feito em outra versão do emulador ({meta.Nucleo} {meta.VersaoNucleo}) e não abre nesta ({Nucleo.Nome} {Nucleo.Versao}).");
        }
        try
        {
            var estado = File.ReadAllBytes(Arquivo(n, ".state"));
            return estado.Length > 0 ? (estado, meta) : throw new IOException("estado vazio");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ErroSlot(CodigoErro.SaveIncompativel, $"{Rotulo(n, maiuscula: true)} está danificado e não abre.", ex);
        }
    }

    /// <summary>Apaga um slot numerado. Apagar um slot vazio não é erro.</summary>
    /// <exception cref="ErroSlot"><c>INVALIDO</c> (auto ou fora dos slots) ou <c>INTERNO</c>.</exception>
    public void Apagar(NumeroSlot n)
    {
        ExigirNumerado(n, "apagar");
        try
        {
            // O .json primeiro: dali em diante o slot está vazio, mesmo se o resto falhar.
            foreach (var extensao in new[] { ".json", ".state", ".png" })
            {
                File.Delete(Arquivo(n, extensao));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ErroSlot(CodigoErro.Interno, $"Não deu para apagar o slot {n.Valor}.", ex);
        }
    }

    private MetadadosSlot Gravar(NumeroSlot n, ReadOnlySpan<byte> estado, ReadOnlySpan<byte> png, long? tempoS, int? disco)
    {
        if (estado.IsEmpty)
        {
            throw new ErroSlot(CodigoErro.Interno, "O emulador não entregou o estado do jogo.");
        }
        var meta = new MetadadosSlot(_relogio.GetLocalNow(), Nucleo.Nome, Nucleo.Versao, Nucleo.Sistema, tempoS, disco);
        var estadoFinal = Arquivo(n, ".state");
        var imagemFinal = Arquivo(n, ".png");
        var metaFinal = Arquivo(n, ".json");
        var estadoTemp = estadoFinal + ".tmp";
        var imagemTemp = imagemFinal + ".tmp";
        var metaTemp = metaFinal + ".tmp";
        try
        {
            Directory.CreateDirectory(Pasta);
            _preparar(estadoTemp, estado);
            _preparar(imagemTemp, png);
            _preparar(metaTemp, JsonSerializer.SerializeToUtf8Bytes(meta, JsonPonte.Opcoes));

            File.Delete(metaFinal);
            File.Move(estadoTemp, estadoFinal, overwrite: true);
            File.Move(imagemTemp, imagemFinal, overwrite: true);
            File.Move(metaTemp, metaFinal);
            return meta;
        }
        catch (IOException ex) when (GravacaoAtomica.DiscoCheio(ex))
        {
            throw new ErroSlot(CodigoErro.DiscoCheio, "O disco está cheio. Libere espaço e salve de novo.", ex);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ErroSlot(CodigoErro.Interno, $"Não deu para gravar {Rotulo(n, maiuscula: false)}.", ex);
        }
        finally
        {
            foreach (var temporario in new[] { estadoTemp, imagemTemp, metaTemp })
            {
                try { File.Delete(temporario); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // O próximo save recria o temporário. Preserve o erro original.
                }
            }
        }
    }

    private void ExigirNumerado(NumeroSlot n, string acao)
    {
        if (n.EhAuto)
        {
            throw new ErroSlot(CodigoErro.Invalido, acao == "salvar"
                ? "O auto-save só é gravado ao sair do jogo."
                : "O auto-save não pode ser apagado pelo painel.");
        }
        ExigirNoIntervalo(n);
    }

    private void ExigirNoIntervalo(NumeroSlot n)
    {
        if (Quantidade == 0)
        {
            throw new ErroSlot(CodigoErro.Invalido, "Este sistema não tem saves.");
        }
        if (!n.EhAuto && n.Valor > Quantidade)
        {
            throw new ErroSlot(CodigoErro.Invalido, $"Este sistema tem {Quantidade} slots; o slot {n.Valor} não existe.");
        }
    }

    private static string Rotulo(NumeroSlot n, bool maiuscula) =>
        n.EhAuto ? (maiuscula ? "O auto-save" : "o auto-save") : (maiuscula ? "O slot " : "o slot ") + n.Valor.ToString(CultureInfo.InvariantCulture);
}
