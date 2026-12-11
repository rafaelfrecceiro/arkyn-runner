// SPDX-License-Identifier: GPL-2.0-or-later
using Arkyn.Core.Contrato.Ponte;

namespace Arkyn.Runner.Entrada;

/// <summary>Teclas da janela do jogo que já passaram pela máquina de atalhos do Arkyn.</summary>
internal sealed class EntradaTecladoJogo
{
    private readonly Dictionary<int, ushort> _porTecla = [];
    public ushort Botoes { get; private set; }

    public EntradaTecladoJogo(MapaBotoesJogo mapa, Func<string, int?> resolver)
    {
        foreach (var botao in Enum.GetValues<BotaoPad>())
        {
            if (resolver(mapa.Tecla(botao)) is { } tecla)
            {
                _porTecla.TryAdd(tecla, MaquinaAtalhos.Bit(botao));
            }
        }
    }

    public void Apertar(int tecla) => Botoes |= _porTecla.GetValueOrDefault(tecla);

    public void Soltar(int tecla) => Botoes &= (ushort)~_porTecla.GetValueOrDefault(tecla);

    public void Limpar() => Botoes = 0;
}

/// <summary>Traduz os botões físicos que sobraram após os atalhos para os botões do núcleo.</summary>
internal sealed class MapaControleJogo(MapaBotoesJogo mapa)
{
    private readonly (ushort Origem, ushort Destino)[] _trocas = [.. mapa.Controle
        .Where(par => par.Key != par.Value)
        .Select(par => (MaquinaAtalhos.Bit(par.Value), MaquinaAtalhos.Bit(par.Key)))];

    public ushort Aplicar(ushort fisico)
    {
        var resultado = fisico;
        ushort mapeados = 0;
        foreach (var (origem, destino) in _trocas)
        {
            resultado &= (ushort)~origem;
            if ((fisico & origem) != 0)
            {
                mapeados |= destino;
            }
        }
        return (ushort)(resultado | mapeados);
    }
}
