// SPDX-License-Identifier: GPL-2.0-or-later
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using Arkyn.Core.Contrato;
using Arkyn.Core.Rewind;
using Arkyn.Runner.Diagnostico;
using Arkyn.Runner.Entrada;
using Arkyn.Runner.Libretro;

namespace Arkyn.Runner.Laco;

internal sealed record OpcoesMedicao(
    string Nucleo,
    string Rom,
    string PastaSistema,
    string PastaSaves,
    double Segundos = PoliticaRewind.SegundosPadrao,
    int Intervalo = 1,
    int CapturasPorChave = 60,
    long TetoBytes = PoliticaRewind.TetoPadraoBytes,
    int Velocidade = 12,
    int Aquecimento = 600,
    int TicksVelocidade = 600,
    int InicioJogo = 200,
    string? QuadroFinal = null,
    IReadOnlyDictionary<string, string>? OpcoesNucleo = null);

/// <summary>
/// Medição do rewind e do N× sem janela nem áudio (spike T-006). Com o roteiro de entrada determinístico:
/// <list type="number">
/// <item>aquece (o jogo sai da tela de título no quadro <c>InicioJogo</c> e anda 300 quadros);</item>
/// <item>roda <c>Segundos</c> de relógio capturando a cada <c>Intervalo</c> quadros: mede o <c>retro_run</c>, o
/// <c>serialize</c>, o empilhar (XOR + LZ4) e a memória do anel;</item>
/// <item>desempilha tudo como o rewind faria (desempilhar + <c>unserialize</c> + 1 <c>retro_run</c>) e confere cada
/// estado pelo SHA-256 guardado na captura;</item>
/// <item>roda <c>TicksVelocidade</c> ticks de 60 Hz a N× (N <c>retro_run</c> + a captura do relógio) e mede o tick.</item>
/// </list>
/// A última linha (<c>rewind-resumo</c>) é chave=valor, para o <c>scripts/medir-rewind.ps1</c> montar a tabela.
/// </summary>
internal static class MedicaoRewind
{
    /// <summary>Um tick de 60 Hz. O N× é "sustentado" se o p99 do tick couber nele com folga para vídeo e eventos.</summary>
    public const double TickMs = 1000.0 / 60;
    public const double FolgaMs = 2.5;

    public static int Rodar(OpcoesMedicao o)
    {
        try
        {
            using var nucleo = Nucleo.Carregar(o.Nucleo, new ConfigNucleo(o.PastaSistema, o.PastaSaves, o.OpcoesNucleo));
            if (!nucleo.CarregarJogo(o.Rom))
            {
                Log.Erro("O núcleo recusou o jogo.");
                return (int)CodigoSaidaRunner.JogoRecusado;
            }
            var ok = Executar(nucleo, o);
            return ok ? 0 : 1;
        }
        catch (DllNotFoundException ex)
        {
            Log.Erro("Núcleo ausente ou inválido: " + ex.Message);
            return (int)CodigoSaidaRunner.NucleoAusente;
        }
    }

    private static bool Executar(Nucleo nucleo, OpcoesMedicao o)
    {
        var inv = CultureInfo.InvariantCulture;
        var roteiro = new EntradaJogando(o.InicioJogo);
        nucleo.Entrada = roteiro;
        for (var i = 0; i < Math.Max(o.Aquecimento, o.InicioJogo + 300); i++)
        {
            nucleo.Rodar();
            nucleo.DescartarAudio();
        }

        var tamanho = nucleo.TamanhoEstado;
        var estado = new byte[tamanho];
        var anel = new AnelRewind(tamanho, o.CapturasPorChave, o.TetoBytes);
        var capturas = (int)Math.Round(o.Segundos * PoliticaRewind.QuadrosRelogioPorSegundo / o.Intervalo);
        var run = new Amostras(capturas * o.Intervalo);
        var ser = new Amostras(capturas);
        var emp = new Amostras(capturas);
        var bytesChave = new Amostras();
        var bytesDelta = new Amostras(capturas);
        var hashes = new List<byte[]>(capturas);
        var sw = new Stopwatch();
        Log.Info(string.Create(inv, $"rewind: núcleo {nucleo.NomeNucleo} {nucleo.VersaoNucleo} · estado {tamanho:N0} bytes · {capturas} capturas (intervalo {o.Intervalo}, chave a cada {o.CapturasPorChave}) · teto {o.TetoBytes / 1048576.0:0} MB"));

        for (var c = 0; c < capturas; c++)
        {
            for (var i = 0; i < o.Intervalo; i++)
            {
                sw.Restart();
                nucleo.Rodar();
                run.Add(sw.Elapsed.TotalMilliseconds);
                nucleo.DescartarAudio();
            }
            if (nucleo.TamanhoEstado != tamanho)
            {
                Log.Aviso($"rewind: o tamanho do estado mudou de {tamanho} para {nucleo.TamanhoEstado} na captura {c}; medição interrompida.");
                return false;
            }
            sw.Restart();
            if (!nucleo.SerializarEm(estado))
            {
                Log.Erro("rewind: retro_serialize falhou.");
                return false;
            }
            ser.Add(sw.Elapsed.TotalMilliseconds);
            var antes = anel.BytesCapturas;
            var segmentos = anel.Segmentos;
            sw.Restart();
            anel.Empilhar(estado);
            emp.Add(sw.Elapsed.TotalMilliseconds);
            var tamanhoCaptura = anel.BytesCapturas - antes;
            if (anel.Segmentos > segmentos || c == 0)
            {
                bytesChave.Add(tamanhoCaptura);
            }
            else if (tamanhoCaptura > 0)
            {
                bytesDelta.Add(tamanhoCaptura);
            }
            hashes.Add(SHA256.HashData(estado));
        }
        var memoria = anel.BytesUsados;
        var noAnel = anel.Quantidade;
        var bytesPorCaptura = anel.Quantidade == 0 ? 0 : (double)anel.BytesCapturas / anel.Quantidade;
        if (o.QuadroFinal is not null)
        {
            Bmp.Gravar(o.QuadroFinal, nucleo.Quadro, nucleo.LarguraQuadro, nucleo.AlturaQuadro, nucleo.Formato);
        }

        // Rewind: desempilhar → unserialize → 1 quadro, como o laço fará segurando M1.
        var des = new Amostras(noAnel);
        var uns = new Amostras(noAnel);
        var passo = new Amostras(noAnel);
        var erradas = 0;
        for (var k = 0; k < noAnel; k++)
        {
            sw.Restart();
            anel.Desempilhar(estado);
            var tDes = sw.Elapsed.TotalMilliseconds;
            if (!SHA256.HashData(estado).AsSpan().SequenceEqual(hashes[hashes.Count - 1 - k]))
            {
                erradas++;
            }
            sw.Restart();
            nucleo.Desserializar(estado);
            var tUns = sw.Elapsed.TotalMilliseconds;
            sw.Restart();
            nucleo.Rodar();
            nucleo.DescartarAudio();
            var tRun = sw.Elapsed.TotalMilliseconds;
            des.Add(tDes);
            uns.Add(tUns);
            passo.Add(tDes + tUns + tRun);
        }

        var (tick, fatorMax, sustentado) = MedirVelocidade(nucleo, anel, estado, o);

        var custoCapturaMs = ser.Media + emp.Media;
        var recomendado = PoliticaRewind.Recomendar(bytesPorCaptura, anel.BytesBuffers, custoCapturaMs, o.Segundos, o.TetoBytes);
        Log.Info($"rewind: retro_run (ms) {run.Resumo()} · média {run.Media.ToString("0.000", inv)}");
        Log.Info($"rewind: serialize (ms) {ser.Resumo()} · empilhar XOR+LZ4 (ms) {emp.Resumo()}");
        Log.Info(string.Create(inv, $"rewind: chave comprimida {bytesChave.Media:N0} bytes · delta comprimido p50 {bytesDelta.P(50):N0} · p95 {bytesDelta.P(95):N0} · máx {bytesDelta.Max:N0} bytes · média por captura {bytesPorCaptura:N0} bytes ({bytesPorCaptura * 100 / tamanho:0.00}% do estado)"));
        Log.Info(string.Create(inv, $"rewind: anel com {noAnel} capturas ({PoliticaRewind.SegundosCobertos(noAnel, o.Intervalo):0.0} s) em {memoria / 1048576.0:0.00} MB (buffers {anel.BytesBuffers / 1048576.0:0.00} MB) · descartadas {anel.Descartadas}"));
        Log.Info($"rewind: passo do rewind (ms) {passo.Resumo()} · desempilhar {des.Resumo()} · unserialize {uns.Resumo()} · estados errados {erradas}/{noAnel}");
        Log.Info(string.Create(inv, $"rewind: {o.Velocidade}x tick (ms) p50 {tick.P(50):0.00} · p95 {tick.P(95):0.00} · p99 {tick.P(99):0.00} · máx {tick.Max:0.00} · ticks > {TickMs:0.00} ms: {tick.AcimaDe(TickMs)}/{o.TicksVelocidade} · fator máx {fatorMax:0.0}x · sustentado {(sustentado ? "sim" : "não")}"));
        Log.Info(string.Create(inv,
            $"rewind-resumo nucleo={nucleo.NomeNucleo.Replace(' ', '_')} estado={tamanho} chave={o.CapturasPorChave} intervalo={o.Intervalo} serP50={ser.P(50):0.000} serP95={ser.P(95):0.000} empP50={emp.P(50):0.000} empP95={emp.P(95):0.000} deltaP50={bytesDelta.P(50):0} chaveMedia={bytesChave.Media:0} porCaptura={bytesPorCaptura:0} mb30s={memoria / 1048576.0:0.00} segundos={PoliticaRewind.SegundosCobertos(noAnel, o.Intervalo):0.0} passoP95={passo.P(95):0.000} erradas={erradas} runMedia={run.Media:0.000} tickP99={tick.P(99):0.00} fatorMax={fatorMax:0.0} sustentado={(sustentado ? "sim" : "nao")} recomendado={recomendado}"));
        return erradas == 0;
    }

    /// <summary>N×: N retro_run por tick de 60 Hz + a captura do relógio (o anel recomeça vazio).</summary>
    private static (Amostras Tick, double FatorMax, bool Sustentado) MedirVelocidade(Nucleo nucleo, AnelRewind anel, byte[] estado, OpcoesMedicao o)
    {
        anel.Limpar();
        var tick = new Amostras(o.TicksVelocidade);
        var sw = new Stopwatch();
        var total = Stopwatch.StartNew();
        for (var t = 0; t < o.TicksVelocidade; t++)
        {
            sw.Restart();
            for (var v = 0; v < o.Velocidade; v++)
            {
                nucleo.Rodar();
                nucleo.DescartarAudio();
            }
            if (t % o.Intervalo == 0 && nucleo.SerializarEm(estado))
            {
                anel.Empilhar(estado);
            }
            tick.Add(sw.Elapsed.TotalMilliseconds);
        }
        var fatorMax = o.TicksVelocidade * o.Velocidade / total.Elapsed.TotalSeconds / 60;
        return (tick, fatorMax, tick.P(99) <= TickMs - FolgaMs);
    }
}
