// SPDX-License-Identifier: MIT
using System.Collections.Frozen;

namespace Arkyn.Core.Contrato.Ponte;

/// <summary>Tipos de um método: <c>typeof(Vazio)</c> quando o campo (<c>p</c> ou <c>r</c>) não existe no envelope.</summary>
public sealed record DefMetodo(Type P, Type R);

/// <summary>
/// Tabela do contrato §7.1 no lado C#: método → (p, r) e evento → p. O despacho do Shell confere cada
/// atendente contra esta tabela, e o teste de fixtures confere que ela bate com <c>contrato/fixtures/</c>.
/// </summary>
public static class ContratoPonte
{
    private static readonly Type V = typeof(Vazio);

    public static FrozenDictionary<string, DefMetodo> Metodos { get; } = new Dictionary<string, DefMetodo>
    {
        ["app.estado"] = new(V, typeof(AppEstadoR)),
        ["app.sair"] = new(V, V), // v5 (DU-15, ADR-017)
        ["app.minimizar"] = new(V, V), // v5
        ["fs.raizes"] = new(V, typeof(FsRaizesR)),
        ["fs.listar"] = new(typeof(FsListarP), typeof(FsListarR)), // v9: arquivos? (T-143)
        ["pastas.listar"] = new(V, typeof(PastasR)),
        ["pastas.adicionar"] = new(typeof(CaminhoP), typeof(PastasR)),
        ["pastas.remover"] = new(typeof(IdP), typeof(PastasR)),
        ["biblioteca.varrer"] = new(V, typeof(IniciadaR)),
        ["biblioteca.listar"] = new(V, typeof(BibliotecaListarR)),
        ["jogo.detalhe"] = new(typeof(IdP), typeof(JogoDetalheR)),
        ["jogo.corrigir"] = new(typeof(JogoCorrigirP), typeof(JogoR)),
        ["tags.criar"] = new(typeof(NomeP), typeof(TagsR)),
        ["tags.apagar"] = new(typeof(IdP), typeof(TagsR)),
        ["jogo.tags"] = new(typeof(JogoTagsP), typeof(JogoR)),
        ["contas.estado"] = new(V, typeof(ContasEstadoR)),
        ["contas.conectar"] = new(typeof(ContasConectarP), typeof(ContaR)),
        ["contas.desconectar"] = new(typeof(ServicoP), typeof(ContaR)),
        ["nucleos.instalar"] = new(typeof(NucleosInstalarP), typeof(IniciadaR)),
        ["nucleos.reinstalar"] = new(typeof(SistemaP), typeof(IniciadaR)),
        ["jogo.abrir"] = new(typeof(JogoAbrirP), typeof(JogoAbrirR)), // v12: esperarMs?
        ["jogo.cancelar"] = new(typeof(IdP), V), // v12 (ADR-027)
        ["painel.salvar"] = new(typeof(PainelSalvarP), typeof(SlotsR)),
        ["painel.carregar"] = new(typeof(PainelCarregarP), V),
        ["painel.apagar"] = new(typeof(PainelApagarP), typeof(SlotsR)),
        ["painel.velocidade"] = new(typeof(VelocidadeX), typeof(VelocidadeX)),
        ["painel.fechar"] = new(V, V),
        ["painel.reiniciar"] = new(V, V),
        ["painel.sair"] = new(V, V),
        ["painel.disco"] = new(typeof(PainelDiscoP), V), // v9 (O2-E6b)
        ["painel.imagem"] = new(typeof(PainelImagemP), typeof(PainelImagemR)), // v12 (ADR-020, DU-39c)
        ["bios.importar"] = new(typeof(BiosImportarP), typeof(BiosImportarR)), // v9 (U-04, T-143)
        ["backup.estado"] = new(V, typeof(BackupEstadoR)), // v9 (§4.6, ADR-021)
        ["backup.fazer"] = new(V, typeof(IniciadaR)),
        ["backup.listar"] = new(V, typeof(BackupListarR)),
        ["backup.comparar"] = new(typeof(BackupIdP), typeof(BackupCompararR)),
        ["backup.restaurar"] = new(typeof(BackupRestaurarP), V),
        ["bios.baixar"] = new(typeof(BiosBaixarP), typeof(IniciadaR)), // v11 (ADR-023)
        ["sync.vps.conectar"] = new(typeof(SyncVpsConectarP), V),
        ["sync.vps.criarConta"] = new(typeof(Sync.UsuarioSenhaSync), V),
        ["sync.vps.entrarConta"] = new(typeof(Sync.UsuarioSenhaSync), V),
        ["sync.vps.gerarCodigo"] = new(V, typeof(Sync.CodigoPareamentoSync)),
        ["sync.vps.desconectar"] = new(V, V),
        ["sync.estado"] = new(V, typeof(SyncEstadoR)), // v11 (§4.8, ADR-024)
        ["sync.resolver"] = new(typeof(SyncResolverP), V),
        ["sync.pular"] = new(typeof(SyncPularP), V), // v11, adendo 1 (T-186)
        ["config.ler"] = new(V, typeof(Config)),
        ["config.gravar"] = new(typeof(ConfigParcial), typeof(Config)),
        ["controles.capturar"] = new(V, typeof(ControlesCapturarR)), // v6: sem p
        ["atualizacao.verificar"] = new(V, typeof(AtualizacaoVerificarR)),
        ["atualizacao.instalar"] = new(V, V),
        ["dados.apagarTudo"] = new(typeof(DadosApagarTudoP), V),
        ["log.ui"] = new(typeof(LogUiP), V),
        ["jogo.naoFunciona"] = new(typeof(JogoNaoFuncionaP), typeof(JogoR)), // v13 (§4.9, ADR-028)
        ["limpeza.resumo"] = new(V, typeof(LimpezaResumoR)),
        ["limpeza.conferir"] = new(typeof(LimpezaIdsP), typeof(LimpezaConferirR)),
        ["limpeza.apagar"] = new(typeof(LimpezaApagarP), typeof(IniciadaR)),
    }.ToFrozenDictionary(StringComparer.Ordinal);

    public static FrozenDictionary<string, Type> Eventos { get; } = new Dictionary<string, Type>
    {
        ["varredura.progresso"] = typeof(VarreduraProgresso),
        ["varredura.fim"] = typeof(VarreduraFim),
        ["jogos.alterados"] = typeof(JogosAlterados),
        ["arte.progresso"] = typeof(ArteProgresso),
        ["nucleos.progresso"] = typeof(NucleosProgresso),
        ["nucleos.erro"] = typeof(NucleosErro),
        ["rede.status"] = typeof(RedeStatus),
        ["jogo.iniciado"] = typeof(JogoIniciado),
        ["painel.abrir"] = typeof(PainelAbrir),
        ["jogo.encerrado"] = typeof(JogoEncerrado),
        ["atualizacao.progresso"] = typeof(AtualizacaoProgresso),
        ["backup.progresso"] = typeof(BackupProgresso), // v9 (§4.6)
        ["backup.fim"] = typeof(BackupFim),
        ["bios.fim"] = typeof(BiosFim), // v11 (ADR-023)
        ["sync.progresso"] = typeof(SyncProgresso), // v11 (§4.8)
        ["sync.status"] = typeof(SyncStatus),
        ["limpeza.progresso"] = typeof(LimpezaProgresso), // v13 (§4.9)
        ["limpeza.fim"] = typeof(LimpezaFim),
    }.ToFrozenDictionary(StringComparer.Ordinal);
}
