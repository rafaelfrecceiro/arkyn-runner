// SPDX-License-Identifier: MIT
using System.Text.RegularExpressions;
using Arkyn.Core.Contrato.Ponte;

namespace Arkyn.Core.Catalogo;

/// <summary>Regras do catálogo (§6.3, RN-01, RN-06, RN-13). Cada problema vira uma linha legível.</summary>
public static partial class ValidadorCatalogo
{
    /// <summary>Velocidades que o Runner sabe rodar (F9: 1x, 2x, 4x, 6x, 8x, 12x).</summary>
    public static readonly IReadOnlyList<int> VelocidadesSuportadas = [1, 2, 4, 6, 8, 12];

    /// <summary>RN-13: 10 slots manuais por jogo, além do auto.</summary>
    public const int SlotsPorJogo = NumeroSlot.Maximo;

    /// <summary>Como a varredura resolve uma extensão ambígua.</summary>
    public static readonly IReadOnlySet<string> TratamentosAmbiguidade = new HashSet<string>(StringComparer.Ordinal) { "conteudo" };

    public static ResultadoCatalogo Validar(CatalogoSistemas catalogo)
    {
        var problemas = new List<string>();
        if (catalogo.Versao != CatalogoSistemas.VersaoAtual)
        {
            problemas.Add($"versao {catalogo.Versao} não suportada (esperado {CatalogoSistemas.VersaoAtual}).");
        }

        foreach (var (ext, tratamento) in catalogo.ExtensoesAmbiguas)
        {
            if (!Extensao().IsMatch(ext))
            {
                problemas.Add($"extensoesAmbiguas: \"{ext}\" não é uma extensão válida.");
            }
            if (!TratamentosAmbiguidade.Contains(tratamento))
            {
                problemas.Add($"extensoesAmbiguas[{ext}]: tratamento \"{tratamento}\" desconhecido.");
            }
        }

        var validos = new List<SistemaCatalogo>();
        var vistos = new HashSet<SistemaId>();
        foreach (var sistema in catalogo.Sistemas)
        {
            var nome = sistema.Id.ToString().ToLowerInvariant();
            var doSistema = new List<string>();
            if (!vistos.Add(sistema.Id))
            {
                doSistema.Add("id repetido.");
            }
            ValidarSistema(sistema, nome, doSistema);
            problemas.AddRange(doSistema.Select(p => $"{nome}: {p}"));
            if (doSistema.Count == 0)
            {
                validos.Add(sistema);
            }
        }

        // Extensão em mais de um sistema só passa se o catálogo disser como resolver.
        foreach (var grupo in catalogo.Sistemas.SelectMany(s => s.Extensoes.Distinct().Select(e => (e, s.Id))).GroupBy(x => x.e))
        {
            var donos = grupo.Select(x => x.Id).Distinct().ToList();
            if (donos.Count > 1 && !catalogo.ExtensoesAmbiguas.ContainsKey(grupo.Key))
            {
                problemas.Add($"extensão {grupo.Key} aparece em {string.Join(", ", donos.Select(d => d.ToString().ToLowerInvariant()))} sem tratamento em extensoesAmbiguas.");
            }
        }

        return new ResultadoCatalogo(catalogo with { Sistemas = validos }, problemas);
    }

    private static void ValidarSistema(SistemaCatalogo s, string id, List<string> p)
    {
        if (string.IsNullOrWhiteSpace(s.Nome)) { p.Add("nome vazio."); }
        if (string.IsNullOrWhiteSpace(s.Sigla)) { p.Add("sigla vazia."); }
        if (s.Cor != $"sis-{id}") { p.Add($"cor \"{s.Cor}\" deveria ser o token sis-{id}."); }

        if (s.Extensoes.Count == 0) { p.Add("sem extensões."); }
        foreach (var ext in s.Extensoes.Where(e => !Extensao().IsMatch(e)))
        {
            p.Add($"extensão \"{ext}\" inválida (minúsculas, com ponto).");
        }
        foreach (var ext in s.Extensoes.GroupBy(e => e).Where(g => g.Count() > 1))
        {
            p.Add($"extensão {ext.Key} repetida.");
        }

        var n = s.Nucleo;
        if (!IdNucleo().IsMatch(n.Id)) { p.Add($"nucleo.id \"{n.Id}\" inválido."); }
        if (n.Arquivo != $"{n.Id}_libretro.dll") { p.Add($"nucleo.arquivo \"{n.Arquivo}\" deveria ser {n.Id}_libretro.dll."); }
        if (string.IsNullOrWhiteSpace(n.Nome)) { p.Add("nucleo.nome vazio."); }
        if (string.IsNullOrWhiteSpace(n.Versao)) { p.Add("nucleo.versao vazia."); }
        if (string.IsNullOrWhiteSpace(n.Licenca)) { p.Add("nucleo.licenca vazia."); }
        if (!FonteValida(n.Fonte)) { p.Add($"nucleo.fonte \"{n.Fonte}\" deveria ser uma URL HTTPS (v8)."); }
        if (!UrlNucleo().IsMatch(n.Url) || n.Url.Contains("..", StringComparison.Ordinal))
        {
            p.Add($"nucleo.url \"{n.Url}\" deveria ser relativa à VPS: nucleos/<nome>.zip.");
        }
        if (!Sha256().IsMatch(n.Sha256)) { p.Add("nucleo.sha256 deveria ter 64 dígitos hexadecimais minúsculos."); }

        foreach (var b in s.Bios)
        {
            if (!CaminhoBiosValido(s.Id, b.Arquivo)) { p.Add($"bios \"{b.Arquivo}\": nome de arquivo inválido."); }
            if (b.Md5.Count == 0) { p.Add($"bios {b.Arquivo}: sem MD5 aceito (RN-06)."); }
            foreach (var md5 in b.Md5.Where(m => !Md5().IsMatch(m)))
            {
                p.Add($"bios {b.Arquivo}: MD5 \"{md5}\" deveria ter 32 dígitos hexadecimais minúsculos.");
            }
        }
        foreach (var b in s.Bios.GroupBy(b => b.Arquivo, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
        {
            p.Add($"bios {b.Key} repetida.");
        }
        ValidarBiosV21(s, p);
        ValidarSalvos(n, p);
        if (n.ArquivosSistema is { } arquivos && (arquivos.Count == 0
            || arquivos.Any(a => a.Split('/').Any(parte => parte.Length == 0 || parte.All(c => c == '.')
                || parte.EndsWith('.') || parte.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_' or '.'))))))
        {
            p.Add("nucleo.arquivosSistema deve listar arquivos relativos à pasta system do pacote.");
        }

        ValidarRecursos(s, p);

        // (v20, contrato v10, T-159) O analogico é obrigatório na leitura; o dispositivo, se vier, é um nome procurado
        // nas descrições do núcleo (§6.3).
        if (s.Entrada.Dispositivo is { } dispositivo && (dispositivo.Length is 0 or > 40 || dispositivo.Trim() != dispositivo))
        {
            p.Add($"entrada.dispositivo \"{dispositivo}\" deveria ser um nome de 1 a 40 caracteres, sem espaço nas pontas.");
        }

        var arcade = s.Id is SistemaId.Arcade or SistemaId.Mame;
        if (s.ScreenscraperId < 1) { p.Add("screenscraperId inválido."); } // (B-118) arcade e MAME = 75 (Mame)
        if (string.IsNullOrWhiteSpace(s.ThumbnailsNome)) { p.Add("thumbnailsNome vazio."); }
        if ((!arcade && s.Dats.Count == 0) || s.Dats.Any(string.IsNullOrWhiteSpace)) { p.Add("dats vazio."); }
    }

    /// <summary>
    /// (v21, §6.3) <c>regiao</c> é U, E ou J, sem repetir; com região, a obrigatória é só a U (as outras são exigidas
    /// pelo Shell conforme o jogo). <c>opcaoSemArquivo</c> só em BIOS opcional, com chave e valor preenchidos.
    /// </summary>
    private static void ValidarBiosV21(SistemaCatalogo s, List<string> p)
    {
        foreach (var b in s.Bios)
        {
            if (b.Regiao is { } regiao && !BiosCatalogo.Regioes.Contains(regiao))
            {
                p.Add($"bios {b.Arquivo}: regiao \"{regiao}\" deveria ser U, E ou J.");
            }
            if (b.Regiao is not null && b.Obrigatoria != (b.Regiao == "U"))
            {
                p.Add($"bios {b.Arquivo}: com região, só a U é obrigatória (as outras o Shell exige pelo jogo).");
            }
            if (b.OpcaoSemArquivo is { } opcoes)
            {
                if (b.Obrigatoria)
                {
                    p.Add($"bios {b.Arquivo}: opcaoSemArquivo só vale em BIOS opcional.");
                }
                if (opcoes.Count == 0 || opcoes.Any(o => !OpcaoNucleo().IsMatch(o.Key) || string.IsNullOrWhiteSpace(o.Value)))
                {
                    p.Add($"bios {b.Arquivo}: opcaoSemArquivo precisa de opções do núcleo com nome e valor.");
                }
            }
        }
        foreach (var g in s.Bios.Where(b => b.Regiao is not null).GroupBy(b => b.Regiao).Where(g => g.Count() > 1))
        {
            p.Add($"bios: região {g.Key} repetida.");
        }
        if (s.Bios.Any(b => b.Regiao is not null) && !s.Bios.Any(b => b.Regiao == "U"))
        {
            p.Add("bios por região sem a U (a dos jogos sem região).");
        }
    }

    private static bool CaminhoBiosValido(SistemaId sistema, string arquivo)
    {
        var prefixo = sistema switch
        {
            SistemaId.Arcade => "fbneo/",
            SistemaId.Mame => "mame/bios/",
            SistemaId.Ps2 => "pcsx2/bios/",
            _ => "",
        };
        return arquivo.StartsWith(prefixo, StringComparison.Ordinal)
            && ArquivoBios().IsMatch(arquivo[prefixo.Length..]);
    }

    /// <summary>(v21, §6.3) <c>nucleo.salvos</c>: padrão com um <c>*</c> e extensão; nome estável que não colide com os saves do Arkyn.</summary>
    private static void ValidarSalvos(NucleoCatalogo n, List<string> p)
    {
        if (n.Salvos is not { } salvos)
        {
            return;
        }
        if (salvos.Count == 0)
        {
            p.Add("nucleo.salvos vazio (sem arquivos, omita o campo).");
        }
        foreach (var salvo in salvos)
        {
            if (!PadraoSalvoValido(salvo.Padrao))
            {
                p.Add($"nucleo.salvos: padrao \"{salvo.Padrao}\" deveria ter uma única estrela no lugar do nome da ROM.");
            }
            if (!NomeSalvo().IsMatch(salvo.Nome) || salvo.Nome.StartsWith("auto.", StringComparison.OrdinalIgnoreCase)
                || salvo.Nome.StartsWith("slot-", StringComparison.OrdinalIgnoreCase) || salvo.Nome.EndsWith(".srm", StringComparison.OrdinalIgnoreCase))
            {
                p.Add($"nucleo.salvos: nome \"{salvo.Nome}\" inválido ou igual a um save do Arkyn (auto.*, slot-*, *.srm).");
            }
        }
        foreach (var g in salvos.GroupBy(x => x.Nome, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
        {
            p.Add($"nucleo.salvos: nome {g.Key} repetido.");
        }
    }

    /// <summary>v8: URL absoluta, só HTTPS, com host e sem usuário/senha (igual ao <c>UrlHttps</c> do Zod da UI).</summary>
    private static bool FonteValida(string fonte) =>
        Uri.TryCreate(fonte, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps
        && uri.HostNameType == UriHostNameType.Dns
        && uri.Host.Contains('.', StringComparison.Ordinal)
        && uri.UserInfo.Length == 0
        && !fonte.Any(char.IsWhiteSpace);

    private static void ValidarRecursos(SistemaCatalogo s, List<string> p)
    {
        var r = s.Recursos;
        if (r.Slots != SlotsPorJogo) { p.Add($"recursos.slots {r.Slots} (RN-13 pede {SlotsPorJogo})."); }

        var v = r.Velocidades;
        if (v.Count == 0 || v[0] != 1) { p.Add("recursos.velocidades precisa começar em 1."); }
        if (v.Any(x => !VelocidadesSuportadas.Contains(x))) { p.Add($"recursos.velocidades fora de {string.Join("/", VelocidadesSuportadas)}."); }
        if (v.Zip(v.Skip(1)).Any(par => par.Second <= par.First)) { p.Add("recursos.velocidades precisa ser crescente e sem repetição."); }

        // RN-01: o grupo decide o que o sistema oferece.
        switch (s.Grupo)
        {
            case GrupoSistema.Retro when s.Id is SistemaId.Arcade or SistemaId.Mame:
                // ADR-026: as velocidades e o rewind são negociados com os recursos do driver.
                break;
            case GrupoSistema.Retro:
                if (!r.Rewind) { p.Add("grupo retro precisa de rewind (RN-01)."); }
                if (!v.SequenceEqual(VelocidadesSuportadas)) { p.Add("grupo retro precisa de 1x a 12x completos (RN-01)."); }
                break;
            case GrupoSistema.Moderno:
                if (r.Rewind) { p.Add("grupo moderno não tem rewind (RN-01)."); }
                break;
        }

        if (r.Rewind && s.Rewind is null) { p.Add("rewind ligado sem o bloco rewind.intervaloQuadros."); }
        if (!r.Rewind && s.Rewind is not null) { p.Add("bloco rewind presente num sistema sem rewind."); }
        if (s.Rewind is { IntervaloQuadros: < 1 or > 8 }) { p.Add($"rewind.intervaloQuadros {s.Rewind.IntervaloQuadros} fora de 1..8."); }
    }

    [GeneratedRegex(@"^\.[a-z0-9]{1,5}$")]
    private static partial Regex Extensao();

    [GeneratedRegex(@"^[a-z0-9_]{2,40}$")]
    private static partial Regex IdNucleo();

    [GeneratedRegex(@"^nucleos/[a-z0-9_.-]+\.zip$")]
    private static partial Regex UrlNucleo();

    [GeneratedRegex(@"^[0-9a-f]{64}$")]
    private static partial Regex Sha256();

    [GeneratedRegex(@"^[0-9a-f]{32}$")]
    private static partial Regex Md5();

    [GeneratedRegex(@"^[A-Za-z0-9_.-]{1,64}$")]
    private static partial Regex ArquivoBios();

    [GeneratedRegex(@"^[a-z0-9_]{1,64}$")]
    private static partial Regex OpcaoNucleo();

    public static bool PadraoSalvoValido(string padrao) => PadraoSalvo().IsMatch(padrao);

    [GeneratedRegex(@"^(?:[a-z0-9_-]+/)*(?:\*\.[a-z0-9]{1,5}|\*/[a-z0-9_-]+)$")]
    private static partial Regex PadraoSalvo();

    [GeneratedRegex(@"^[a-z0-9_-]{1,32}\.[a-z0-9]{1,5}$")]
    private static partial Regex NomeSalvo();
}
