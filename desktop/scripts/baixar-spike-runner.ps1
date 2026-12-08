# Baixa os insumos dos spikes do Runner (T-005, T-006) para <repo>\roms\_spike\ (fora do git).
# - Núcleos (os 6 do MVP, ADR-004): buildbot oficial do libretro (nightly x86_64), conferidos pelo CRC32 que o
#   próprio buildbot publica no .index-extended (é o CRC da DLL extraída, o mesmo que o atualizador do RetroArch
#   compara). O SHA-256 do que foi baixado fica em hashes.txt, porque o nightly muda todo dia.
# - ROMs: homebrew de licença livre, das releases oficiais no GitHub, conferidas por SHA-256 fixado aqui (igual ao
#   "digest" que o GitHub publica no asset, quando a release tem; as antigas não têm).
# - PS1: o PCSX ReARMed roda com a BIOS HLE embutida quando não acha BIOS real. Serve só para medir (DU-6: o app
#   exige BIOS real).
# Uso (de qualquer pasta): powershell -ExecutionPolicy Bypass -File desktop\scripts\baixar-spike-runner.ps1
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
Add-Type -AssemblyName System.IO.Compression.FileSystem

$repo = Resolve-Path (Join-Path $PSScriptRoot '..\..')
$destino = Join-Path $repo 'roms\_spike'
$pastaNucleos = Join-Path $destino 'nucleos'
$pastaJogos = Join-Path $destino 'jogos'
New-Item -ItemType Directory -Force $pastaNucleos, $pastaJogos | Out-Null

Add-Type -TypeDefinition @'
public static class Crc32Arkyn {
    static readonly uint[] T = Tabela();
    static uint[] Tabela() {
        var t = new uint[256];
        for (uint i = 0; i < 256; i++) { uint c = i; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1; t[i] = c; }
        return t;
    }
    public static string Hex(byte[] d) {
        uint c = 0xFFFFFFFFu;
        foreach (var b in d) c = T[(c ^ b) & 0xFF] ^ (c >> 8);
        return (c ^ 0xFFFFFFFFu).ToString("x8");
    }
}
'@

function Get-Sha256([string]$caminho) { (Get-FileHash -Algorithm SHA256 $caminho).Hash.ToLowerInvariant() }

# Extrai uma única entrada do zip para um nome fixo (sem caminho vindo do zip: nada de zip slip).
function Expand-Entrada([string]$zip, [string]$entrada, [string]$saida) {
    $arquivo = [IO.Compression.ZipFile]::OpenRead($zip)
    try {
        $e = $arquivo.Entries | Where-Object { $_.FullName -eq $entrada } | Select-Object -First 1
        if (-not $e) { throw "Entrada $entrada não existe em $zip." }
        [IO.Compression.ZipFileExtensions]::ExtractToFile($e, $saida, $true)
    } finally { $arquivo.Dispose() }
}

$base = 'https://buildbot.libretro.com/nightly/windows/x86_64/latest'
$indice = [Text.Encoding]::UTF8.GetString((Invoke-WebRequest -UseBasicParsing "$base/.index-extended").Content) -split "`n"
$linhasHash = @()

foreach ($nucleo in 'gambatte', 'fceumm', 'snes9x', 'genesis_plus_gx', 'mgba', 'pcsx_rearmed') {
    $nomeDll = "${nucleo}_libretro.dll"
    $zip = "$nomeDll.zip"
    $linha = $indice | Where-Object { $_ -match " $([regex]::Escape($zip))\s*$" } | Select-Object -First 1
    if (-not $linha) { throw "Núcleo $zip não está no índice do buildbot." }
    $data, $crcEsperado, $null = $linha.Trim() -split '\s+'
    $tmp = Join-Path $destino $zip
    $dllTmp = Join-Path $destino "tmp-$nomeDll"
    Invoke-WebRequest -UseBasicParsing "$base/$zip" -OutFile $tmp
    Expand-Entrada $tmp $nomeDll $dllTmp
    Remove-Item $tmp
    $crc = [Crc32Arkyn]::Hex([IO.File]::ReadAllBytes($dllTmp))
    if ($crc -ne $crcEsperado) { Remove-Item $dllTmp; throw "CRC32 de $nomeDll = $crc, o buildbot diz $crcEsperado." }
    $dll = Join-Path $pastaNucleos $nomeDll
    Move-Item -Force $dllTmp $dll
    $linhasHash += "$nucleo  build $data  crc32-dll $crc  sha256-dll $(Get-Sha256 $dll)"
    Write-Host "ok  $nucleo ($data, crc32 $crc)"
}

# Sha = SHA-256 do arquivo baixado (o zip, quando há Entrada). Conferidos no primeiro download (2026-12-05).
$jogos = @(
    @{ Arquivo = 'libbet.gb'; Url = 'https://github.com/pinobatch/libbet/releases/download/v0.08/libbet.gb'
       Licenca = 'Zlib (pinobatch/libbet v0.08)'; Sha = '3607412031c8287cf878299ce96e581e85b852dde703806343b95576fa3ff1a9' },
    @{ Arquivo = 'thwaite.nes'; Url = 'https://github.com/pinobatch/thwaite-nes/releases/download/v0.04/thwaite.nes'
       Licenca = 'GPL-3.0 (pinobatch/thwaite-nes v0.04)'; Sha = 'a2df24d9c9f72e56c2fdc4c703becc47a5700ad0158da8208247635ebeb3779c' },
    @{ Arquivo = 'shmup.sfc'; Url = 'https://github.com/k0b3n4irb/opensnes/releases/download/v0.56.0/opensnes-examples_v0.56.0.zip'
       Entrada = 'opensnes-examples_v0.56.0/examples/bin/shmup.sfc'
       Licenca = 'MIT (k0b3n4irb/opensnes v0.56.0, exemplo shmup)'; Sha = '55e80f99564387312703bfa400311bcfcb46bf533a4f00e7aae54c16d2ded5b0' },
    @{ Arquivo = 'alexvsbus.md'; Url = 'https://github.com/M374LX/alexvsbus-md/releases/download/pre3/alexvsbus-md-pre3.zip'
       Entrada = 'alexvsbus-md-pre3/alexvsbus-pre3.md'
       Licenca = 'GPL-3.0 + CC BY-SA 4.0 (M374LX/alexvsbus-md pre3)'; Sha = 'eea48b73298b7d38e69557cba291eaf05cf20f637d8faeaa032a53de2c562710' },
    @{ Arquivo = 'BlindJump.gba'; Url = 'https://github.com/evanbowman/blind-jump-portable/releases/download/2021.11.20.0/BlindJump.gba'
       Licenca = 'MIT (evanbowman/blind-jump-portable 2021.11.20.0)'; Sha = '597d11e93567f14f97ba4bc44bf41691b5e0fbac8dd169e6b559bb9086a1739d' },
    @{ Arquivo = 'TETRADE_PSX.cue'; Url = 'https://github.com/Logan-Campbell/Tetrade/releases/download/v1.0/TETRADE_PSX.cue'
       Licenca = 'MIT (Logan-Campbell/Tetrade v1.0)'; Sha = '98cb45d15241900c8459176e833be5edee78120763ac4d91d79d24020b10d67a' },
    @{ Arquivo = 'TETRADE_PSX.bin'; Url = 'https://github.com/Logan-Campbell/Tetrade/releases/download/v1.0/TETRADE_PSX.bin'
       Licenca = 'MIT (Logan-Campbell/Tetrade v1.0)'; Sha = '2f41feba2023cbdcd9c1c3d4cfc3d8d1a7f1a2de0afea2e7a050b84640d6eaf8' }
)
foreach ($j in $jogos) {
    $saida = Join-Path $pastaJogos $j.Arquivo
    $baixado = if ($j.Entrada) { Join-Path $destino "tmp-$($j.Arquivo).zip" } else { $saida }
    Invoke-WebRequest -UseBasicParsing $j.Url -OutFile $baixado
    $sha = Get-Sha256 $baixado
    if ($sha -ne $j.Sha) { Remove-Item $baixado; throw "SHA-256 de $(Split-Path -Leaf $baixado) = $sha, esperado $($j.Sha)." }
    if ($j.Entrada) {
        Expand-Entrada $baixado $j.Entrada $saida
        Remove-Item $baixado
        $linhasHash += "$($j.Arquivo)  $($j.Licenca)  sha256-zip $sha  sha256 $(Get-Sha256 $saida)"
    } else {
        $linhasHash += "$($j.Arquivo)  $($j.Licenca)  sha256 $sha"
    }
    Write-Host "ok  $($j.Arquivo) ($($j.Licenca))"
}

$linhasHash | Set-Content -Encoding utf8 (Join-Path $destino 'hashes.txt')
Write-Host "Pronto: $destino"
