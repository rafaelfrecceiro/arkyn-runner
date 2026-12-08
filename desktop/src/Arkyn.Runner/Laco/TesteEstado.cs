// SPDX-License-Identifier: GPL-2.0-or-later
using System.Diagnostics;
using System.Security.Cryptography;
using Arkyn.Core.Contrato;
using Arkyn.Runner.Diagnostico;
using Arkyn.Runner.Entrada;
using Arkyn.Runner.Libretro;

namespace Arkyn.Runner.Laco;

/// <summary>
/// Prova de determinismo do save/load em memória, sem janela nem áudio (aceite da T-005):
/// aquece, <c>serialize</c>, roda N quadros com o roteiro de entrada (hash H1), <c>unserialize</c>, roda os
/// mesmos N quadros com o mesmo roteiro (hash H2). Passa se H1 = H2 e se os quadros mudaram durante a janela
/// (senão a prova seria trivial). O hash cobre todos os N quadros, não só o último.
/// </summary>
internal static class TesteEstado
{
    public const int QuadrosAquecimento = 120;

    public sealed record Resultado(string Nucleo, int TamanhoEstado, double MsSerializar, double MsDesserializar,
        string Hash1, string Hash2, int Distintos1, int Distintos2, string HashUltimo1, string HashUltimo2)
    {
        public bool Iguais => Hash1 == Hash2 && HashUltimo1 == HashUltimo2;
        public bool Passou => Iguais && Distintos1 > 1;
    }

    public static int Rodar(string dll, string rom, int quadros, string pastaSistema, string pastaSaves)
    {
        try
        {
            using var nucleo = Nucleo.Carregar(dll, new ConfigNucleo(pastaSistema, pastaSaves));
            if (!nucleo.CarregarJogo(rom))
            {
                Log.Erro("O núcleo recusou o jogo.");
                return (int)CodigoSaidaRunner.JogoRecusado;
            }
            var r = Executar(nucleo, quadros);
            Log.Info($"teste-estado núcleo={r.Nucleo} estado={r.TamanhoEstado} bytes serialize={r.MsSerializar:0.000} ms unserialize={r.MsDesserializar:0.000} ms");
            Log.Info($"teste-estado H1={r.Hash1} distintos={r.Distintos1} último={r.HashUltimo1}");
            Log.Info($"teste-estado H2={r.Hash2} distintos={r.Distintos2} último={r.HashUltimo2}");
            Log.Info($"teste-estado iguais={(r.Iguais ? "sim" : "não")} resultado={(r.Passou ? "PASSOU" : "FALHOU")}");
            Relatorio.Ambiente(nucleo);
            return r.Passou ? 0 : 1;
        }
        catch (DllNotFoundException ex)
        {
            Log.Erro("Núcleo ausente ou inválido: " + ex.Message);
            return (int)CodigoSaidaRunner.NucleoAusente;
        }
    }

    public static Resultado Executar(Nucleo nucleo, int quadros)
    {
        var roteiro = new EntradaRoteiro();
        nucleo.Entrada = roteiro;
        for (var i = 0; i < QuadrosAquecimento; i++)
        {
            nucleo.Rodar();
            nucleo.DescartarAudio();
        }

        var sw = Stopwatch.StartNew();
        var estado = nucleo.Serializar();
        var msSer = sw.Elapsed.TotalMilliseconds;
        var inicio = roteiro.Quadro;

        var (h1, d1, u1) = RodarComHash(nucleo, quadros);

        sw.Restart();
        if (!nucleo.Desserializar(estado))
        {
            throw new InvalidOperationException("retro_unserialize falhou.");
        }
        var msDes = sw.Elapsed.TotalMilliseconds;
        roteiro.Quadro = inicio;

        var (h2, d2, u2) = RodarComHash(nucleo, quadros);
        return new Resultado($"{nucleo.NomeNucleo} {nucleo.VersaoNucleo}", estado.Length, msSer, msDes, h1, h2, d1, d2, u1, u2);
    }

    private static (string Hash, int Distintos, string Ultimo) RodarComHash(Nucleo nucleo, int quadros)
    {
        using var total = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var distintos = new HashSet<string>(StringComparer.Ordinal);
        var ultimo = "";
        for (var i = 0; i < quadros; i++)
        {
            nucleo.Rodar();
            nucleo.DescartarAudio();
            var q = nucleo.Quadro;
            total.AppendData(q);
            ultimo = Convert.ToHexStringLower(SHA256.HashData(q));
            distintos.Add(ultimo);
        }
        return (Convert.ToHexStringLower(total.GetHashAndReset()), distintos.Count, ultimo);
    }
}
