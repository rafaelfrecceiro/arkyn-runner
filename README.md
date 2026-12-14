# Arkyn Runner 1.1.0-alpha.3

Código-fonte do **Arkyn Runner**, o motor de jogo do [Arkyn](https://arkyn.freccs.com.br/), uma central de emulação para Windows 11. O Runner é um host [libretro](https://www.libretro.com/) próprio, em C# com SDL3: abre um jogo por processo, carrega o núcleo do emulador, desenha em tela cheia e cuida de rewind, save states, velocidade e do painel por cima do jogo.

Esta é a fonte do `Arkyn.Runner.exe` distribuído na versão **1.1.0-alpha.3** do Arkyn, exportada do commit `c59a7b3` do repositório do app. Cada versão publicada vira um commit e uma tag `v<versão>` aqui.

## O que tem aqui
| Pasta | O que é | Licença |
|---|---|---|
| `desktop/src/Arkyn.Runner/` | O Runner (executável) | GPL-2.0-or-later |
| `desktop/src/Arkyn.Core/` | Domínio que o Runner liga: catálogo de sistemas, identificação, slots, rewind e as mensagens do pipe | MIT (`desktop/src/Arkyn.Core/LICENSE`) |
| `desktop/src/Arkyn.Core/Identificacao/identificacao.db` | Índice de identificação de jogos embutido no Core | dados do libretro-database (ver `TERCEIROS.md`) |
| `desktop/ferramentas/Arkyn.Dats/` | A ferramenta que gera o `identificacao.db` a partir dos DATs | GPL-2.0-or-later |
| `desktop/tests/Arkyn.Runner.Tests/` | Testes do Runner (xUnit) | GPL-2.0-or-later |
| `desktop/contrato/fixtures/pipe/` | Exemplos JSON de cada mensagem do pipe | GPL-2.0-or-later |
| `desktop/scripts/baixar-spike-runner.ps1` | Baixa núcleos e ROMs livres para os testes com núcleo de verdade | GPL-2.0-or-later |

O resto do Arkyn (a janela principal, a interface e os serviços) é outro programa e não faz parte deste repositório. Ele só **lança** o Runner como um processo separado e conversa com ele por um pipe nomeado; não liga o código do Runner.

## Licença
O Runner é software livre: você pode redistribuí-lo e modificá-lo nos termos da GNU General Public License, versão 2 ou (a seu critério) qualquer versão posterior, publicada pela Free Software Foundation. O texto da versão 2 está em `LICENSE`. Cada arquivo `.cs` traz o identificador SPDX da sua licença.

O `Arkyn.Core` (`desktop/src/Arkyn.Core/`) é distribuído sob a licença MIT.

Os núcleos libretro não fazem parte deste repositório: o app os baixa à parte, cada um com a sua licença e o seu fonte (lista na página de licenças do site: https://arkyn.freccs.com.br/licencas.html). As bibliotecas de terceiros estão em `TERCEIROS.md`.

## Como compilar
Pré-requisitos: Windows 10 ou 11 x64 e o .NET SDK fixado em `desktop/global.json`.

```powershell
cd desktop
dotnet build Arkyn.Runner.slnx
dotnet test Arkyn.Runner.slnx
```

A solução também abre no Visual Studio Community (`desktop/Arkyn.Runner.slnx`). O executável sai em `desktop/src/Arkyn.Runner/bin/<configuração>/net10.0-windows/Arkyn.Runner.exe`.

Os testes que rodam um núcleo de verdade ficam como ignorados enquanto os insumos não existem. Para rodá-los, baixe os núcleos e as ROMs livres (homebrew, conferidos por SHA-256) com:

```powershell
powershell -ExecutionPolicy Bypass -File desktop/scripts/baixar-spike-runner.ps1
```

Eles vão para `roms/_spike/` na raiz do repositório, fora do git.

## O protocolo do pipe
O app inicia o Runner com `--pedido <arquivo.json>` (jogo, núcleo, pastas, atalhos) e `--pipe <nome>`. Pelo pipe nomeado, os dois trocam mensagens JSON, uma por linha:
- do app para o Runner: `salvar`, `carregar`, `apagar`, `velocidade`, `reiniciar`, `retomar`, `sair`;
- do Runner para o app: `pronto`, `batimento`, `painel`, `slot`, `erro`, `fim`.

Há um exemplo de cada mensagem em `desktop/contrato/fixtures/pipe/` (`pedido.json`, `shell/*.json`, `runner/*.json`). Os tipos ficam em `desktop/src/Arkyn.Core/Contrato/Pipe/`.

## Índice de identificação
O `identificacao.db` é gerado pela `desktop/ferramentas/Arkyn.Dats/` a partir dos DATs do libretro-database num commit fixado (`dats.json`, conferidos por SHA-256). Para modificá-lo, mude o `dats.json` e rode a ferramenta (instruções em `desktop/ferramentas/Arkyn.Dats/README.md`).

## Contribuições
Este repositório é uma cópia publicada a cada versão do Arkyn, sem o histórico de desenvolvimento. Relatos de problemas são bem-vindos; mudanças entram no repositório do app e aparecem aqui na versão seguinte.
