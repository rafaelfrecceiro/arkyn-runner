param([string]$Arquivo)
$ErrorActionPreference = 'Stop'

$commit = '1433173220a7eaede6a9ed7a18e94117be1821e0'
$sha256 = '044d51d6a206ebef00536b9cd31c9b90310d99fe0f760a5cbf250aff1c821312'
$saida = Join-Path $PSScriptRoot 'saida'
New-Item -ItemType Directory -Force $saida | Out-Null

if (-not $Arquivo) {
    $Arquivo = Join-Path $saida "rcheevos-$commit.zip"
    if (-not (Test-Path -LiteralPath $Arquivo)) {
        Invoke-WebRequest -Uri "https://codeload.github.com/RetroAchievements/rcheevos/zip/$commit" -OutFile $Arquivo
    }
}
if ((Get-FileHash -LiteralPath $Arquivo).Hash -ne $sha256) {
    throw 'O SHA-256 do rcheevos não corresponde à revisão fixada.'
}

$fonte = Join-Path $saida "rcheevos-$commit"
Expand-Archive -LiteralPath $Arquivo -DestinationPath $saida -Force
$origemProjeto = Join-Path $fonte 'test/rcheevos-test.vcxproj'

# O projeto oficial já lista os fontes. A DLL inclui só os arquivos da biblioteca.
[xml]$projeto = Get-Content -LiteralPath $origemProjeto -Raw
$ns = [System.Xml.XmlNamespaceManager]::new($projeto.NameTable)
$ns.AddNamespace('ms', $projeto.DocumentElement.NamespaceURI)
$projeto.SelectSingleNode('//ms:ConfigurationType', $ns).InnerText = 'DynamicLibrary'
foreach ($fonteC in $projeto.SelectNodes('//ms:ItemGroup/ms:ClCompile', $ns)) {
    if (-not $fonteC.Include.StartsWith('..\src\', [StringComparison]::Ordinal)) {
        [void]$fonteC.ParentNode.RemoveChild($fonteC)
    }
}
foreach ($config in $projeto.SelectNodes('//ms:ClCompile/ms:PreprocessorDefinitions', $ns)) {
    $config.InnerText = $config.InnerText.Replace('RC_CLIENT_SUPPORTS_RAINTEGRATION;', '') + ';RC_SHARED'
}
$projetoDll = Join-Path $fonte 'test/rcheevos.vcxproj'
$projeto.Save($projetoDll)

$vswhere = Join-Path ([Environment]::GetEnvironmentVariable('ProgramFiles(x86)')) 'Microsoft Visual Studio/Installer/vswhere.exe'
$visualStudio = & $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (-not $visualStudio) {
    throw 'Nenhum Visual Studio com o compilador C++ x64 foi encontrado.'
}
$msbuild = Join-Path $visualStudio 'MSBuild/Current/Bin/amd64/MSBuild.exe'
$destino = Join-Path $saida 'x64'
$intermediario = Join-Path $saida 'obj'
& $msbuild $projetoDll /p:Configuration=Release /p:Platform=x64 /p:PlatformToolset=v143 "/p:OutDir=$destino/" "/p:IntDir=$intermediario/" /nologo /v:quiet
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$dll = Join-Path $destino 'rcheevos.dll'
Copy-Item -LiteralPath (Join-Path $fonte 'LICENSE') -Destination (Join-Path $destino 'LICENSE-rcheevos.txt')
Add-Type -Path (Join-Path $PSScriptRoot 'VerificarAbi.cs')
[Arkyn.Conquistas.VerificarAbi]::Executar($dll)
Get-FileHash -LiteralPath $dll
