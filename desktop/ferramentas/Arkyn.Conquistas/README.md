# Arkyn.Conquistas

Compila a DLL x64 de [rcheevos 12.5.0](https://github.com/RetroAchievements/rcheevos/releases/tag/v12.5.0) para o Runner. Usa o Visual Studio com C++ x64 e o toolset v143.

```powershell
pwsh -File desktop/ferramentas/Arkyn.Conquistas/compilar.ps1
```

O script confere o SHA-256 da fonte, gera `saida/x64/rcheevos.dll` com a licença MIT e testa a chamada pelo .NET. O teste calcula o hash de um cartucho NES sintético, abre um cliente em softcore e recebe um desbloqueio ao ler um byte simulado. Use `-Arquivo` para reaproveitar o ZIP exato da revisão fixada.

O Runner carrega a DLL compilada ao lado do executável. O instalador inclui a DLL e a licença. Para validar com o FCEUmm dos insumos do Runner, execute:

```powershell
dotnet test desktop/tests/Arkyn.Runner.Tests -c Release --filter FullyQualifiedName~ConquistasTests
```

O teste usa um cartucho criado durante a execução e um transporte HTTP simulado. Verifica o modo softcore, o desbloqueio pela memória do núcleo, o progresso no cache e a entrega de um envio pendente depois de reabrir a sessão.
