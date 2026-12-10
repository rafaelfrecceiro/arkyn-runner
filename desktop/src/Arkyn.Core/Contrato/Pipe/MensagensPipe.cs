// SPDX-License-Identifier: MIT
using System.Text.Json;
using System.Text.Json.Serialization;
using Arkyn.Core.Contrato.Ponte;

namespace Arkyn.Core.Contrato.Pipe;

/// <summary>
/// Mensagens do pipe Shell ↔ Runner (§7.2 v3): uma linha JSON por mensagem, com o mesmo rigor da ponte (§7).
/// O discriminador vem primeiro: <c>"e"</c> do Runner para o Shell e <c>"c"</c> do Shell para o Runner.
/// Cada mensagem tem uma fixture em <c>contrato/fixtures/pipe/</c> (T-021). v9 (T-117): <c>painel.discos?</c> e o comando <c>disco</c>.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "e", UnknownDerivedTypeHandling = JsonUnknownDerivedTypeHandling.FailSerialization)]
[JsonDerivedType(typeof(RunnerPronto), "pronto")]
[JsonDerivedType(typeof(RunnerBatimento), "batimento")]
[JsonDerivedType(typeof(RunnerPainel), "painel")]
[JsonDerivedType(typeof(RunnerSlot), "slot")]
[JsonDerivedType(typeof(RunnerErro), "erro")]
[JsonDerivedType(typeof(RunnerFim), "fim")]
[JsonDerivedType(typeof(RunnerCarregado), "carregado")]
[JsonDerivedType(typeof(RunnerQuadro), "quadro")]
public abstract record MensagemRunner;

/// <summary>
/// (v12, ADR-027) Núcleo e jogo carregados e o 1º quadro pronto fora da tela, com a janela escondida. Só quando o pedido
/// trouxe <c>abertura</c>; o Runner espera o <see cref="ShellMostrar"/>.
/// </summary>
public sealed record RunnerCarregado : MensagemRunner;

/// <summary>(v12, ADR-020) Resposta ao <see cref="ShellImagem"/>: o quadro da pausa redesenhado (nome no <c>tmp</c>) e a área.</summary>
public sealed record RunnerQuadro(string Quadro, Area Area) : MensagemRunner;

/// <summary>Primeiro quadro apresentado. <c>Hwnd</c> é a janela do jogo (para trazer de volta à frente).</summary>
public sealed record RunnerPronto(long Hwnd, string Nucleo) : MensagemRunner;

/// <summary>A cada 2 s, inclusive com o painel aberto; sem batimento por 6 s, o Shell considera o Runner travado.</summary>
public sealed record RunnerBatimento(long JogadoS) : MensagemRunner;

/// <summary>
/// Botão do painel: o jogo já está pausado e o quadro gravado em <c>tmp\</c>. <c>Velocidade</c> = a do M2.
/// <c>Discos</c> (v9, O2-E6b) é o mesmo do <c>painel.abrir</c>, omitido em jogo de um disco só. <c>Area</c> (v12) = o
/// retângulo do jogo na janela, em px físicos.
/// </summary>
public sealed record RunnerPainel(
    string Quadro, Area Area, IReadOnlyList<Slot> Slots, int Velocidade,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Discos? Discos = null) : MensagemRunner;

/// <summary>Depois de gravar, carregar ou apagar um slot (v2: <c>acao</c>).</summary>
public sealed record RunnerSlot(AcaoSlot Acao, NumeroSlot Slot) : MensagemRunner;

[JsonConverter(typeof(EnumCamel<AcaoSlot>))]
public enum AcaoSlot { Salvo, Carregado, Apagado }

/// <summary>Erro recuperável de um comando (o jogo segue); <c>Mensagem</c> já em pt-BR, pronta para a tela.</summary>
public sealed record RunnerErro(CodigoErro Codigo, string Mensagem) : MensagemRunner;

/// <summary>
/// Antes de sair com código 0. v12: <c>Quadro</c> (nome no <c>tmp</c>) e <c>Area</c> vêm juntos e só com
/// <c>motivo: "saiu"</c> (o último quadro "como na tela").
/// </summary>
public sealed record RunnerFim(
    long JogadoS,
    MotivoEncerramento Motivo,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Quadro = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Area? Area = null) : MensagemRunner, IJsonOnDeserialized
{
    void IJsonOnDeserialized.OnDeserialized()
    {
        if ((Quadro is null) != (Area is null) || (Quadro is not null && Motivo != MotivoEncerramento.Saiu))
        {
            throw new JsonException("fim: quadro e area vêm juntos e só com motivo 'saiu'.");
        }
    }
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "c", UnknownDerivedTypeHandling = JsonUnknownDerivedTypeHandling.FailSerialization)]
[JsonDerivedType(typeof(ShellRetomar), "retomar")]
[JsonDerivedType(typeof(ShellSalvar), "salvar")]
[JsonDerivedType(typeof(ShellCarregar), "carregar")]
[JsonDerivedType(typeof(ShellApagar), "apagar")]
[JsonDerivedType(typeof(ShellVelocidade), "velocidade")]
[JsonDerivedType(typeof(ShellReiniciar), "reiniciar")]
[JsonDerivedType(typeof(ShellSair), "sair")]
[JsonDerivedType(typeof(ShellDisco), "disco")]
[JsonDerivedType(typeof(ShellMostrar), "mostrar")]
[JsonDerivedType(typeof(ShellImagem), "imagem")]
public abstract record ComandoShell;

/// <summary>
/// (v12, ADR-027) Depois do <see cref="RunnerCarregado"/>: o Runner mostra a janela e funde para o jogo. <c>Imagem</c> = o
/// nome do arquivo no <c>tmp</c> (PNG ou JPEG) com a captura da WebView; sem ela, a fusão parte do preto.
/// </summary>
public sealed record ShellMostrar(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Imagem = null) : ComandoShell;

/// <summary>(v12, ADR-020) Só com o painel aberto: redesenha o quadro da pausa com os ajustes novos e responde <see cref="RunnerQuadro"/>.</summary>
public sealed record ShellImagem(AjustesImagem Ajustes) : ComandoShell;

/// <summary>Fecha o painel: o Runner se traz para a frente, aplica o latch e retoma.</summary>
public sealed record ShellRetomar : ComandoShell;

/// <summary>Grava um slot numerado; slot ocupado só com <c>Substituir</c> (RN-07). O auto é recusado (RN-02).</summary>
public sealed record ShellSalvar(NumeroSlot Slot, bool Substituir) : ComandoShell;

/// <summary>Carrega o slot (ou o auto) e, se der certo, retoma como no <see cref="ShellRetomar"/>.</summary>
public sealed record ShellCarregar(NumeroSlot Slot) : ComandoShell;

/// <summary>Apaga um slot numerado.</summary>
public sealed record ShellApagar(NumeroSlot Slot) : ComandoShell;

/// <summary>Velocidade do M2, um dos <c>recursos.velocidades</c>.</summary>
public sealed record ShellVelocidade(int X) : ComandoShell;

/// <summary>
/// (v3) Recomeça o jogo do início: <c>retro_reset</c>, anel de rewind zerado e retoma na ordem do
/// <see cref="ShellRetomar"/>. Sem resposta (o Shell responde à UI logo depois de escrever); auto-save e slots intactos.
/// </summary>
public sealed record ShellReiniciar : ComandoShell;

/// <summary>Auto-save e encerra.</summary>
public sealed record ShellSair : ComandoShell;

/// <summary>
/// (v9, O2-E6b) Troca o disco: o Runner ejeta, põe o disco <c>Indice</c> (0 até <c>discos.total - 1</c>), fecha a bandeja
/// e retoma na ordem do <see cref="ShellRetomar"/>. Sem resposta, como o <see cref="ShellReiniciar"/>: o Shell confere a
/// faixa antes de escrever e responde à UI logo depois. O que o Runner recusa (jogo de um disco só, índice fora da faixa,
/// núcleo que não troca) fica no log de erro, e o jogo volta no disco em que estava.
/// </summary>
public sealed record ShellDisco(int Indice) : ComandoShell;

/// <summary>Serialização das linhas do pipe (sem quebra de linha dentro da mensagem).</summary>
public static class JsonPipe
{
    /// <summary>Teto de uma linha, em bytes UTF-8 sem o <c>\n</c> (§7.2 v2): acima disso, a linha é descartada.</summary>
    public const int TamanhoMaximoLinha = 64 * 1024;

    public static string Linha(MensagemRunner mensagem) => JsonSerializer.Serialize(mensagem, JsonPonte.Opcoes);

    public static string Linha(ComandoShell comando) => JsonSerializer.Serialize(comando, JsonPonte.Opcoes);

    /// <exception cref="JsonException">Linha fora do contrato.</exception>
    public static MensagemRunner LerDoRunner(string linha) =>
        JsonSerializer.Deserialize<MensagemRunner>(linha, JsonPonte.Opcoes) ?? throw new JsonException("Mensagem nula no pipe.");

    /// <exception cref="JsonException">Linha fora do contrato.</exception>
    public static ComandoShell LerDoShell(string linha) =>
        JsonSerializer.Deserialize<ComandoShell>(linha, JsonPonte.Opcoes) ?? throw new JsonException("Comando nulo no pipe.");
}
