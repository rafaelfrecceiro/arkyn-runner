# Arkyn.Dats

Gera o índice de identificação offline (`src/Arkyn.Core/Identificacao/identificacao.db`, embutido no Core) a partir dos DATs do [libretro-database](https://github.com/libretro/libretro-database) (ADR-007, T-016).

## Fonte fixada

| | |
|---|---|
| Repositório | `libretro/libretro-database` (GitHub oficial) |
| Commit | `349eee8f742f3990570f210b2f15da7614acab88` (2026-12-05) |
| DATs | No-Intro: NES, SNES, Mega Drive, Master System, Game Boy, Game Boy Color, GBA e, desde a T-174, Game Gear, Atari 2600 e Atari 5200 (`metadat/no-intro/`); Redump: PlayStation e Sega CD (`metadat/redump/`, com serial) |
| Metadados (T-110) | cartuchos: `metadat/genre/`, `releaseyear/`, `developer/` e `maxusers/` de cada sistema; PS1: `metadat/Sony - PlayStation.dat` (psxdatacenter); o Sega CD não tem `metadat` nesse commit |

O commit e o SHA-256 de cada DAT (e de cada `metadat`, no campo `metadados` do DAT) ficam em `dats.json`. A ferramenta baixa de `raw.githubusercontent.com/<repo>/<commit>/<caminho>` e recusa um arquivo cujo SHA-256 não bata. Qual DAT vai para qual sistema vem do campo `dats` do `sistemas.json` (Core); os dois precisam listar os mesmos DATs.

## Rodar (em `desktop/`)

```
dotnet run --project ferramentas/Arkyn.Dats
```

- Os DATs baixados ficam em `ferramentas/Arkyn.Dats/saida/dats/<commit>/` (fora do Git) e são reaproveitados; os `metadat`, em `saida/dats/<commit>/metadat/...`.
- `--saida <arquivo>` grava em outro lugar (padrão: o `identificacao.db` do Core).
- No fim, a ferramenta abre o arquivo com o mesmo leitor do app (`IndiceIdentificacao`) e mostra tamanho, commit, SHA-256 e os rótulos de gênero que o mapa não conhece, com a contagem. A mesma entrada dá o mesmo arquivo byte a byte.
- Depois de gerar: `dotnet test tests/Arkyn.Core.Tests` (os testes da T-016 procuram um jogo conhecido de cada DAT) e commit do `.db` junto com o `dats.json`.

## Atualizar os DATs

1. Troque `commit` em `dats.json` pelo SHA completo (40 dígitos) do commit novo; nunca um branch.
2. `dotnet run --project ferramentas/Arkyn.Dats -- --aceitar-hashes` grava no `dats.json` os SHA-256 do que baixou.
3. Atualize a tabela acima e rode os testes.

## O que entra no índice

- **Cartuchos (No-Intro):** `crc32 + tamanho` de cada rom → nome do DAT e região. O CRC é o do conteúdo **sem cabeçalho**: no NES vale a rom `.unh` do DAT e a `.nes` (com os 16 bytes do iNES) é ignorada (`ignorarExtensoes`); no SNES o DAT já é sem o cabeçalho de copiadora.
- **PS1 (Redump):** serial normalizado (`SLUS00594`) → jogo. Variantes do DAT (`SLUS-00594-0`, `SLUS-01297GH`) cedem ao serial puro. O CRC das trilhas não entra.
- **Sega CD (Redump, v21, T-175):** serial pela chave do `CabecalhoSegaCd` (`T-93175`, `T-93175-01` e o `GM T-93175 -00` do cabeçalho dão `T93175`; `MK-4407` e `4407` dão `4407`), guardado com o prefixo `SCD:` para não se misturar aos do PS1.
- **Nome:** chave do nome completo (`Super Mario World (USA)`) e do título (`Super Mario World`, com a região preferida: World, USA, Europe, Brazil, sem Beta/Proto/Rev), para a varredura identificar pelo nome do arquivo quando não houver hash nem serial (ex.: `.chd`).
- **Metadados (T-110, esquema 2):** ano, gênero, desenvolvedora e jogadores no `jogo`. Cartuchos juntam pelo CRC32 de qualquer rom do jogo (o `metadat` do NES usa o do `.nes`); o PS1, pelo serial (jogadores no `users`; a `description` não entra). O gênero entra **já normalizado** pela `Core/Identificacao/Generos.cs` (um dos 20 da lista, ou nada); a desenvolvedora fica numa tabela à parte, sem as interrogações da fonte ("Sega ???" → "Sega"). O `meta.generos_desconhecidos` guarda os rótulos fora do mapa (`{"Demo":5}` hoje): rótulo novo com 20 entradas ou mais reprova o teste e entra no mapa da `Generos` (nunca vira gênero novo).
- As regras de normalização ficam em `Core/Identificacao/Normalizacao.cs` e `Generos.cs`. Mudou uma regra, regenere o índice.
