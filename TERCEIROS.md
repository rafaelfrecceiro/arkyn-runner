# Componentes de terceiros

O Arkyn Runner 1.1.0-alpha.7 usa os componentes abaixo. As versões são as fixadas em `desktop/Directory.Packages.props`.

## Pacotes NuGet do Runner e do Core
| Pacote | Versão | Licença | Para quê |
|---|---|---|---|
| Serilog | 4.3.0 | Apache-2.0 | Log do Runner |
| Serilog.Sinks.File | 7.0.0 | Apache-2.0 | Log em arquivo diário |
| SkiaSharp | 4.159.0 | MIT (a Skia nativa: BSD-3-Clause) | Pílulas e cola desenhadas por cima do jogo |
| ppy.SDL3-CS | 2026.1002.1 | MIT (a SDL3 nativa que ele traz: zlib) | Janela, vídeo, áudio e controles |
| Microsoft.Data.Sqlite | 10.0.15 | MIT (com o SQLitePCLRaw, Apache-2.0, e o SQLite, domínio público) | Leitura do `identificacao.db` |
| K4os.Compression.LZ4 | 1.3.8 | MIT | Compressão do anel de rewind |
| System.IO.Hashing | 10.0.15 | MIT | CRC32 da identificação |
| SharpCompress | 0.50.12 | MIT | LZMA e Zstandard dos hunks de CD do `.chd` (serial do PS1) |

## Só nos testes
| Pacote | Versão | Licença |
|---|---|---|
| Microsoft.NET.Test.Sdk | 18.12.0 | MIT |
| xunit | 2.9.3 | Apache-2.0 |
| xunit.runner.visualstudio | 3.1.4 | Apache-2.0 |
| NSubstitute | 6.2.0 | BSD-3-Clause |

## Código traduzido
| Arquivos | Origem | Licença |
|---|---|---|
| `desktop/src/Arkyn.Core/Identificacao/Chd/ArquivoChd.cs` e `MapaChd.cs` (leitura do CHD v5) | [libchdr](https://github.com/rtissera/libchdr), que vem do `chd.c` do MAME (Copyright Romain Tisserand e Aaron Giles) | BSD-3-Clause (`LICENSE-libchdr.txt` ao lado) |

## Fonte
| Arquivo | Licença |
|---|---|
| `desktop/src/Arkyn.Runner/Hud/Fontes/Sora.ttf` (Sora, de google/fonts) | SIL Open Font License 1.1 (`OFL.txt` ao lado) |

## Filtros de imagem
| Componente | Origem | Licença |
|---|---|---|
| rcheevos 12.5.0 | [Fonte fixado em 1433173](https://github.com/RetroAchievements/rcheevos/tree/1433173220a7eaede6a9ed7a18e94117be1821e0). O script `desktop/ferramentas/Arkyn.Conquistas/compilar.ps1` confere o ZIP e inclui a licença no pacote. | MIT |
| librashader 0.12.0 (`librashader.dll`, o runtime dos filtros) | [SnowflakePowered/librashader](https://github.com/SnowflakePowered/librashader), baixada do release oficial pelo build do Runner (alvo `ObterLibrashader` do `Arkyn.Runner.csproj`, com o SHA-256 do zip e da DLL conferidos); não fica no repositório | MPL-2.0 (`desktop/src/Arkyn.Runner/Filtros/LICENSE-librashader-MPL-2.0.md`) |
| `Filtros/crt/` (crt-easymode, de EasyMode) | [libretro/slang-shaders](https://github.com/libretro/slang-shaders) no commit `04d615b86b236e391a12306cb5feefc68d408e3c`, os `.slang` sem mudança | GPL (`Filtros/LICENSE-GPL-2.0.txt`) |
| `Filtros/crt-curvo/` (zfast_crt_curvature) e `Filtros/lcd/` (zfast_lcd), de Greg Hogan (SoltanGris42) | o mesmo commit | GPL-2.0 ou posterior |
| `Filtros/suave/` (xbr-lv2 e b-spline, de Hyllian) | o mesmo commit | MIT (no cabeçalho de cada `.slang`) |

Os `.slangp` são nossos (os passes e os parâmetros da curadoria); a tabela dos blobs de cada `.slang` está em `Filtros/LEIA-ME.md`.

## Índice de identificação
O `desktop/src/Arkyn.Core/Identificacao/identificacao.db` é gerado pela `desktop/ferramentas/Arkyn.Dats/` a partir dos DATs do [libretro/libretro-database](https://github.com/libretro/libretro-database) no commit `349eee8f742f3990570f210b2f15da7614acab88` (lista dos DATs e SHA-256 de cada um em `desktop/ferramentas/Arkyn.Dats/dats.json`). Os DATs vêm dos projetos No-Intro e Redump, distribuídos pelo libretro-database.

## Núcleos libretro
Os núcleos (FCEUmm, Snes9x, Genesis Plus GX, Gambatte, mGBA, PCSX ReARMed...) não fazem parte deste repositório: o app os baixa à parte, cada um com a sua licença e um link para o fonte do commit usado. A lista fica em `desktop/src/Arkyn.Core/Catalogo/sistemas.json` (campo `nucleo.fonte`) e na página de licenças do site (https://arkyn.freccs.com.br/licencas.html).
