// SPDX-License-Identifier: GPL-2.0-or-later
using System.Globalization;
using Arkyn.Core.Contrato.Ponte;
using Arkyn.Core.Slots;
using Arkyn.Runner.Diagnostico;
using Arkyn.Runner.Hud;

namespace Arkyn.Runner.Saves;

/// <summary>
/// Saves rápidos da central (§6.4 "Funções da central", DU-19, T-096): o <b>slot atual</b> (só no Runner, não vai no fio
/// nem persiste), salvar e carregar nele, e o anterior e o próximo, cada um com a sua pílula de aviso.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>ao abrir, o slot atual é o de 1 a <c>recursos.slots</c> gravado por último (maior <c>criadoEm</c>); sem nenhum, o 1.
/// O <c>auto</c> nunca é o slot atual;</item>
/// <item>salvar substitui sem perguntar, mesmo ocupado (o RN-07 continua no painel); carregar vazio ou incompatível só
/// mostra a pílula, e o jogo segue;</item>
/// <item>anterior e próximo são circulares e só mudam o número;</item>
/// <item>salvar ou carregar pelo painel também mudam o slot atual (<see cref="Usou"/>);</item>
/// <item>com <c>recursos.slots = 0</c> (ou sem slots), as quatro só mostram "Indisponível neste sistema".</item>
/// </list>
/// </remarks>
internal sealed class SavesRapidos
{
    public const string Indisponivel = "Indisponível neste sistema";

    private readonly SlotsJogo? _slots;
    private readonly AvisosHud _avisos;
    private readonly TimeProvider _relogio;
    private readonly bool _comRewind;

    /// <param name="relogio">Agora e fuso da data do slot ("Slot 4 · 05/12, 22:31"); nulo = o do sistema.</param>
    /// <param name="comRewind">
    /// (T-134) O sistema tem rewind: o "Slot N carregado" ensina a desfazer ("Segure … para desfazer", 8 s). Sem rewind
    /// a pílula não promete o que não há.
    /// </param>
    public SavesRapidos(SlotsJogo? slots, AvisosHud avisos, TimeProvider? relogio = null, bool comRewind = false)
    {
        _slots = slots is { Repositorio.Quantidade: > 0 } ? slots : null;
        _avisos = avisos;
        _relogio = relogio ?? TimeProvider.System;
        _comRewind = comRewind;
        Atual = _slots is null ? NumeroSlot.Minimo : UltimoGravado(_slots.Repositorio);
        if (_slots is not null)
        {
            Log.Info($"Slot atual: {Atual}.");
        }
    }

    /// <summary>O slot atual (1..<c>recursos.slots</c>).</summary>
    public int Atual { get; private set; }

    /// <summary>
    /// Salva no slot atual em segundo plano, substituindo; a pílula sai quando o trio está no disco. A tarefa termina
    /// com o erro (ou nulo); nunca falha.
    /// </summary>
    public Task<ErroSlot?> Salvar()
    {
        if (_slots is null)
        {
            _avisos.Mostrar(Indisponivel, IconeAviso.Alerta);
            return Task.FromResult<ErroSlot?>(null);
        }
        var n = Atual;
        return _slots.Salvar(NumeroSlot.De(n), substituir: true).ContinueWith(t =>
        {
            var erro = t.Result;
            if (erro is null)
            {
                _avisos.Mostrar($"Salvo no slot {n}", IconeAviso.Salvo, miniatura: Miniatura(NumeroSlot.De(n))); // T-201
            }
            else
            {
                _avisos.Mostrar(erro.Codigo == CodigoErro.DiscoCheio ? "Disco cheio: não deu para salvar" : $"Não deu para salvar no slot {n}", IconeAviso.Falha);
            }
            return erro;
        }, TaskScheduler.Default);
    }

    /// <summary>Carrega o slot atual, na thread do laço. Verdadeiro = carregou (o anel do rewind não é zerado).</summary>
    public bool Carregar()
    {
        if (_slots is null)
        {
            _avisos.Mostrar(Indisponivel, IconeAviso.Alerta);
            return false;
        }
        var n = Atual;
        var erro = _slots.Carregar(NumeroSlot.De(n));
        if (erro is null)
        {
            _avisos.Mostrar($"Slot {n} carregado", IconeAviso.Carregado, _comRewind, Miniatura(NumeroSlot.De(n))); // T-201
            return true;
        }
        _avisos.Mostrar(erro.Codigo == CodigoErro.SaveIncompativel ? $"Slot {n} é de outra versão do emulador" : $"Slot {n} está vazio", IconeAviso.Alerta);
        return false;
    }

    /// <summary>
    /// (T-134) O painel carregou um slot (o <c>carregar</c> do pipe deu certo): vira o atual, como no <see cref="Usou"/>,
    /// e a pílula diz o que foi carregado e, com rewind, como desfazer. As falhas o painel já mostra.
    /// </summary>
    public void Carregou(NumeroSlot n)
    {
        Usou(n);
        _avisos.Mostrar(n.EhAuto ? "Auto-save carregado" : $"Slot {n.Valor} carregado", IconeAviso.Carregado, _comRewind, n.EhAuto ? null : Miniatura(n)); // T-201: o auto fica com o ícone
    }

    /// <summary>(T-201) O PNG do slot (o quadro cru, o mesmo da miniatura do painel), para a pílula; nulo sem slots.</summary>
    private string? Miniatura(NumeroSlot n) => _slots?.Repositorio.Arquivo(n, ".png");

    /// <summary>
    /// Slot anterior (circular): só muda o número e mostra a pílula ("Slot 4 · vazio", "Slot 4 · 1 h 12 min" ou, sem
    /// <c>tempoS</c>, a data do save como no painel: "Slot 4 · 05/12, 22:31", T-102).
    /// </summary>
    public void Anterior() => Mudar(-1);

    /// <summary>Próximo slot (circular: depois do último vem o 1).</summary>
    public void Proximo() => Mudar(+1);

    /// <summary>O painel salvou ou carregou um slot numerado: ele vira o atual.</summary>
    public void Usou(NumeroSlot n)
    {
        if (_slots is not null && !n.EhAuto && n.Valor <= _slots.Repositorio.Quantidade)
        {
            Atual = n.Valor;
        }
    }

    /// <summary>"1 h 12 min", "12 min" (o <c>tempoS</c> do slot).</summary>
    public static string Tempo(long segundos)
    {
        var h = segundos / 3600;
        var min = segundos % 3600 / 60;
        return h > 0 ? string.Create(CultureInfo.InvariantCulture, $"{h} h {min} min") : string.Create(CultureInfo.InvariantCulture, $"{min} min");
    }

    /// <summary>
    /// (T-102) A data do save no formato do painel (<c>formatarQuandoMinusculo</c> da UI), no fuso local: "hoje, 22:31",
    /// "ontem, 23:12", "05/12, 22:31" e, de outro ano, "05/12/2025, 22:31".
    /// </summary>
    public static string Quando(DateTimeOffset criadoEm, DateTimeOffset agora, TimeZoneInfo fuso)
    {
        var quando = TimeZoneInfo.ConvertTime(criadoEm, fuso);
        var hoje = TimeZoneInfo.ConvertTime(agora, fuso).Date;
        var hora = quando.ToString("HH:mm", CultureInfo.InvariantCulture);
        if (quando.Date == hoje)
        {
            return $"hoje, {hora}";
        }
        if (quando.Date == hoje.AddDays(-1))
        {
            return $"ontem, {hora}";
        }
        var data = quando.ToString(quando.Year == hoje.Year ? "dd/MM" : "dd/MM/yyyy", CultureInfo.InvariantCulture);
        return $"{data}, {hora}";
    }

    private void Mudar(int passo)
    {
        if (_slots is null)
        {
            _avisos.Mostrar(Indisponivel, IconeAviso.Alerta);
            return;
        }
        var total = _slots.Repositorio.Quantidade;
        Atual = ((Atual - 1 + passo + total) % total) + 1;
        var meta = _slots.Repositorio.Ler(NumeroSlot.De(Atual));
        var estado = meta is null ? "vazio" : meta.TempoS is { } t ? Tempo(t) : Quando(meta.CriadoEm, _relogio.GetUtcNow(), _relogio.LocalTimeZone);
        _avisos.Mostrar($"Slot {Atual} · {estado}", IconeAviso.Slot);
    }

    private static int UltimoGravado(RepositorioSlots repositorio)
    {
        var atual = NumeroSlot.Minimo;
        DateTimeOffset? maisNovo = null;
        for (var i = NumeroSlot.Minimo; i <= repositorio.Quantidade; i++)
        {
            if (repositorio.Ler(NumeroSlot.De(i)) is { } meta && (maisNovo is null || meta.CriadoEm > maisNovo))
            {
                (atual, maisNovo) = (i, meta.CriadoEm);
            }
        }
        return atual;
    }
}
