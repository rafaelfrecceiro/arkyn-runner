// SPDX-License-Identifier: GPL-2.0-or-later
using System.Net;
using Arkyn.Core.Contrato.Ponte;
using Arkyn.Runner.Conquistas;
using Arkyn.Runner.Entrada;
using Arkyn.Runner.Libretro;

namespace Arkyn.Runner.Tests;

public sealed class ConquistasTests
{
    [FactComConquistas]
    public void Jogo_em_softcore_desbloqueia_pela_memoria_e_reenvia_ao_reabrir()
    {
        var pasta = Path.Combine(Path.GetTempPath(), "arkyn-ra-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(pasta);
        try
        {
            var rom = Path.Combine(pasta, "controle.nes");
            CriarRom(rom);
            var cache = CacheConquistas.Arquivo(pasta, "Jogador", "nes", "c-ra");
            using var servidor = new Servidor();
            using var http = new HttpClient(servidor);
            using var nucleo = Nucleo.Carregar(InsumosSpike.Nucleo("fceumm_libretro.dll"), new ConfigNucleo(pasta, pasta));
            Assert.True(nucleo.CarregarJogo(rom, pasta));
            var entrada = new Entrada();
            nucleo.Entrada = entrada;
            var avisos = new List<string>();
            using (var sessao = new SessaoConquistas(nucleo, 7, cache, new TransporteConquistas("Jogador", "token-teste", cache, http), avisos.Add))
            {
                Ate(() => CacheConquistas.Ler(cache)?.Itens.Count == 1, nucleo, sessao);
                Assert.False(Assert.Single(CacheConquistas.Ler(cache)!.Itens).Desbloqueada);
                entrada.A = true;
                Ate(() => avisos.Count != 0 && servidor.Tentativas > 0, nucleo, sessao);
                Assert.Equal(["Primeiro A"], avisos);
                Assert.True(Assert.Single(CacheConquistas.Ler(cache)!.Itens).Desbloqueada);
                Assert.Contains("h=0", servidor.UltimoEnvio);
            }

            var fila = Path.Combine(Path.GetDirectoryName(cache)!, "envios");
            var pendente = Assert.Single(Directory.GetFiles(fila, "*.form", SearchOption.AllDirectories));
            Assert.DoesNotContain("token-teste", File.ReadAllText(pendente));
            servidor.Disponivel = true;
            using var nova = new SessaoConquistas(nucleo, 7, cache, new TransporteConquistas("Jogador", "token-teste", cache, http), avisos.Add);
            Ate(() => !File.Exists(pendente), nucleo, nova);
            Assert.Contains("t=token-teste", servidor.UltimoEnvio);
        }
        finally
        {
            Directory.Delete(pasta, recursive: true);
        }
    }

    private sealed class FactComConquistasAttribute : FactAttribute
    {
        public FactComConquistasAttribute()
        {
            if (!File.Exists(Path.Combine(AppContext.BaseDirectory, "rcheevos.dll")) ||
                !File.Exists(InsumosSpike.Nucleo("fceumm_libretro.dll")))
                Skip = "Compile o rcheevos em desktop/ferramentas/Arkyn.Conquistas e baixe os insumos do Runner.";
        }
    }

    private static void Ate(Func<bool> condicao, Nucleo nucleo, SessaoConquistas sessao)
    {
        Assert.True(SpinWait.SpinUntil(() =>
        {
            sessao.Atualizar();
            nucleo.Rodar();
            sessao.Quadro();
            return condicao();
        }, TimeSpan.FromSeconds(5)), "A integração de conquistas não atingiu o estado esperado.");
    }

    private static void CriarRom(string caminho)
    {
        var bytes = new byte[16 + 16_384];
        new byte[] { 0x4E, 0x45, 0x53, 0x1A, 1 }.CopyTo(bytes, 0);
        // Inicializa a RAM e repete a leitura de A pelo registrador de controle do NES.
        new byte[] {
            0x78, 0xD8, 0xA2, 0xFF, 0x9A, 0xA9, 0, 0x85, 0, 0x8D, 0, 0x20, 0x8D, 1, 0x20,
            0xA9, 1, 0x8D, 0x16, 0x40, 0xA9, 0, 0x8D, 0x16, 0x40, 0xAD, 0x16, 0x40, 0x29, 1, 0x85, 0, 0x4C, 0x0F, 0x80,
        }.CopyTo(bytes, 16);
        bytes[^3] = 0x80; // vetor RESET em $8000.
        File.WriteAllBytes(caminho, bytes);
    }

    private sealed class Entrada : IEntradaRetroPad
    {
        public bool A { get; set; }
        public void Atualizar() { }
        public ushort Botoes(uint porta) => A && porta == 0 ? (ushort)(1 << 8) : (ushort)0;
        public short Analogico(uint porta, uint indice, uint id) => 0;
    }

    private sealed class Servidor : HttpMessageHandler
    {
        public volatile bool Disponivel;
        public volatile int Tentativas;
        public volatile string UltimoEnvio = "";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            var dados = req.Content is null ? "" : await req.Content.ReadAsStringAsync(ct);
            var acao = dados.Split('&')[0];
            var conteudo = acao switch
            {
                "r=login2" => """{"Success":true,"User":"Jogador","Token":"token-teste","Score":0}""",
                "r=achievementsets" => """
                    {"Success":true,"GameId":1234,"Title":"Cartucho de teste","ConsoleId":7,
                     "ImageIconUrl":"https://retroachievements.org/Images/00000.png","RichPresenceGameId":1234,"RichPresencePatch":"",
                     "Sets":[{"AchievementSetId":1111,"GameId":1234,"Title":null,"Type":"core","ImageIconUrl":"https://retroachievements.org/Images/00000.png",
                              "Achievements":[{"ID":5501,"Title":"Primeiro A","Description":"Aperte A","Flags":3,"Points":5,
                                               "MemAddr":"0xH0000=1","Author":"Teste","BadgeName":"00001","Created":1367266583,"Modified":1376929305}],
                              "Leaderboards":[]}]}
                    """,
                "r=startsession" => """{"Success":true,"Unlocks":[],"HardcoreUnlocks":[]}""",
                "r=awardachievement" => Envio(dados),
                _ => """{"Success":true}""",
            };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(conteudo) };
        }

        private string Envio(string dados)
        {
            UltimoEnvio = dados;
            Interlocked.Increment(ref Tentativas);
            if (!Disponivel) throw new HttpRequestException("Rede simulada indisponível.");
            return """{"Success":true,"AchievementID":5501,"Score":0,"SoftcoreScore":5,"AchievementsRemaining":0}""";
        }
    }
}