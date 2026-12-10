# Filtros de imagem do Arkyn Runner (T-199, ADR-020)

Os presets dos filtros CRT, CRT curvo, LCD e Suave, rodados pela [librashader](https://github.com/SnowflakePowered/librashader) 0.12.0 (MPL-2.0). O Nítido não usa shader: é o caminho da 0.4.3 e a reserva quando a librashader ou um preset não carrega.

Esta pasta vai para a saída do Runner como `filtros\` (ao lado do `Arkyn.Runner.exe`), embutida no instalador (DU-39b). Cada filtro é `filtros\<FiltroId>\<FiltroId>.slangp` com os `.slang` ao lado.

## Origem
Todos os `.slang` são cópias **sem mudança** de [`libretro/slang-shaders@04d615b`](https://github.com/libretro/slang-shaders/tree/04d615b86b236e391a12306cb5feefc68d408e3c) (commit `04d615b86b236e391a12306cb5feefc68d408e3c`). Os `.slangp` são nossos: seguem o preset de origem, com os caminhos relativos a esta pasta e os parâmetros da curadoria (T-200) escritos em cada um, para trocar o commit não mudar a imagem. A única diferença de valor para o preset de origem é `GBAGAMMA = 0` no LCD (o "GBA gamma hack" escurecia os meios-tons).

| Filtro | Preset de origem | Arquivo | Caminho no `slang-shaders` | Blob git |
|---|---|---|---|---|
| `crt` | `crt/crt-easymode.slangp` | `crt-easymode.slang` | `crt/shaders/crt-easymode.slang` | `c4deef66a3158d850b6276f698d86b92472049e9` |
| `crt-curvo` | `crt/zfast-crt-curvature.slangp` | `zfast_crt_curvature.slang` | `crt/shaders/zfast_crt/zfast_crt_curvature.slang` | `9bb89c3c52c6355f77e17522e5d6f46bc7a5cca0` |
| `lcd` | `handheld/zfast-lcd.slangp` | `zfast_lcd.slang` | `handheld/shaders/zfast_lcd.slang` | `29088d10d84d79bed096f758b2aff4bd7f77fd3f` |
| `suave` | `edge-smoothing/xbr/xbr-lv2.slangp` | `linearize.slang` | `edge-smoothing/xbr/shaders/support/linearize.slang` | `a892e372f53c54d12d3b0928c5c416663904d228` |
| `suave` | | `xbr-lv2-pass0.slang` | `edge-smoothing/xbr/shaders/xbr-lv2-multipass/xbr-lv2-pass0.slang` | `5409abc5083d6c0bf69a6c2f2ce07e1d15733c48` |
| `suave` | | `xbr-lv2-pass1.slang` | `edge-smoothing/xbr/shaders/xbr-lv2-multipass/xbr-lv2-pass1.slang` | `a187fa41cdec4e20501da9ef969b45c52fa4ed9c` |
| `suave` | | `b-spline-x.slang` | `edge-smoothing/xbr/shaders/support/b-spline-x.slang` | `fd34157b425c917f8cc2ec74b0f9c252b3156861` |
| `suave` | | `b-spline-y.slang` | `edge-smoothing/xbr/shaders/support/b-spline-y.slang` | `a59c112fec15c941b9c370490b4504db02f6c7ce` |
| `suave` | | `delinearize.slang` | `edge-smoothing/xbr/shaders/support/delinearize.slang` | `583a975325349ce9dc2852656ab5d189ad16b315` |

O "blob git" é o `git hash-object` do arquivo: `git -C slang-shaders rev-parse 04d615b:<caminho>` dá o mesmo valor. O teste `FiltrosTests.Shaders_sao_copias_sem_mudanca_do_commit_fixado` confere.

## Licenças
| Filtro | Autor | Licença |
|---|---|---|
| CRT (`crt-easymode`) | EasyMode | GPL ("License: GPL" no arquivo, sem versão; texto da GPL-2.0 em `LICENSE-GPL-2.0.txt`) |
| CRT curvo (`zfast_crt_curvature`) | Greg Hogan (SoltanGris42) | GPL-2.0-or-later (`LICENSE-GPL-2.0.txt`) |
| LCD (`zfast_lcd`) | Greg Hogan (SoltanGris42) | GPL-2.0-or-later (`LICENSE-GPL-2.0.txt`) |
| Suave (`xbr-lv2`, `b-spline-x/y`) | Hyllian | MIT (o texto está no cabeçalho de cada arquivo) |
| Suave (`linearize`, `delinearize`) | sem cabeçalho; mesma pasta e mesmo autor dos passes do xBR no `slang-shaders` | MIT, como o resto do preset (curadoria da T-200) |
| librashader 0.12.0 (`librashader.dll`) | SnowflakePowered (Ronny Chan) e colaboradores | MPL-2.0 (`LICENSE-librashader-MPL-2.0.md`); fonte em [librashader-v0.12.0](https://github.com/SnowflakePowered/librashader/tree/librashader-v0.12.0) |

## A DLL
A `librashader.dll` não fica no repositório. O build do Runner a baixa uma vez da release oficial no GitHub (`librashader-x86_64-windows-v0.12.0-optimized.zip`), confere o SHA-256 do zip e da DLL e a guarda num cache fora do repositório (`%LOCALAPPDATA%\Arkyn.Build\librashader-0.12.0\`); depois, só confere o SHA-256 a cada build. Versão e hashes: alvo `ObterLibrashader` do `Arkyn.Runner.csproj`.
