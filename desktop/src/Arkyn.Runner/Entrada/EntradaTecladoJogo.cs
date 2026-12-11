// SPDX-License-Identifier: GPL-2.0-or-later
using Arkyn.Core.Contrato.Ponte;

namespace Arkyn.Runner.Entrada;

/// <summary>Teclas da janela do jogo que já passaram pela máquina de atalhos do Arkyn.</summary>
internal sealed class EntradaTecladoJogo
{
    private readonly Dictionary<int, ushort> _porTecla = [];
    private readonly int?[] _teclasAnalogico = new int?[8];
    private readonly HashSet<int> _pressionadas = [];
    public ushort Botoes { get; private set; }

    public EntradaTecladoJogo(MapaBotoesJogo mapa, Func<string, int?> resolver, SistemaId? sistema = null)
    {
        foreach (var botao in Enum.GetValues<BotaoPad>())
        {
            if (resolver(mapa.Tecla(botao)) is { } tecla)
            {
                _porTecla.TryAdd(tecla, MaquinaAtalhos.Bit(botao));
            }
        }

        // F/H e T/G no stick esquerdo, J/L e I/K nos C do N64. Remapeamentos de botões têm prioridade.
        string[] eixos = sistema switch
        {
            SistemaId.N64 => ["F", "H", "T", "G", "J", "L", "I", "K"],
            SistemaId.Psp => ["F", "H", "T", "G"],
            _ => [],
        };
        for (var i = 0; i < eixos.Length; i++)
        {
            if (resolver(eixos[i]) is { } tecla && !_porTecla.ContainsKey(tecla))
            {
                _teclasAnalogico[i] = tecla;
            }
        }
    }

    public void Apertar(int tecla)
    {
        Botoes |= _porTecla.GetValueOrDefault(tecla);
        _pressionadas.Add(tecla);
    }

    public void Soltar(int tecla)
    {
        Botoes &= (ushort)~_porTecla.GetValueOrDefault(tecla);
        _pressionadas.Remove(tecla);
    }

    public void Limpar()
    {
        Botoes = 0;
        _pressionadas.Clear();
    }

    public short Analogico(uint porta, uint indice, uint eixo)
    {
        if (porta != 0 || indice > 1 || eixo > 1)
        {
            return 0;
        }
        var offset = (int)(indice * 4 + eixo * 2);
        return (short)((Pressionada(_teclasAnalogico[offset + 1]) - Pressionada(_teclasAnalogico[offset])) * short.MaxValue);
    }

    private int Pressionada(int? tecla) => tecla is { } codigo && _pressionadas.Contains(codigo) ? 1 : 0;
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
