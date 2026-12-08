// SPDX-License-Identifier: GPL-2.0-or-later
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Arkyn.Runner.Diagnostico;
using SDL;
using static SDL.SDL3;

namespace Arkyn.Runner.Audio;

/// <summary>
/// Saída de áudio: um <c>SDL_AudioStream</c> ligado ao dispositivo padrão, na taxa do núcleo (S16 estéreo).
/// A SDL converte para a taxa do dispositivo; a razão de frequência faz o ajuste dinâmico (§6.4).
/// Falta de áudio (o dispositivo pediu mais do que havia na fila, o que vira silêncio = estalo) é contada no
/// callback de pedido da SDL, que roda na thread de áudio.
/// </summary>
internal sealed unsafe class AudioSdl : IDisposable
{
    private static long _faltas;
    private static long _bytesFaltando;

    private readonly SDL_AudioStream* _stream;
    private readonly int _taxa;

    public AudioSdl(int taxaEntrada, float volume)
    {
        _taxa = taxaEntrada;
        var spec = new SDL_AudioSpec { format = SDL_AudioFormat.SDL_AUDIO_S16LE, channels = 2, freq = taxaEntrada };
        _stream = SDL_OpenAudioDeviceStream(SDL_AUDIO_DEVICE_DEFAULT_PLAYBACK, &spec, null, 0);
        if (_stream == null)
        {
            throw new Video.FalhaMidiaException("SDL_OpenAudioDeviceStream: " + SDL_GetError());
        }
        // Volume dos jogos (config.volumeJogos, v4): o "volume" do pedido vira o ganho do stream (0..1). O log mostra o
        // ganho que a SDL guardou, lido de volta.
        if (!SDL_SetAudioStreamGain(_stream, volume))
        {
            Log.Erro("SDL_SetAudioStreamGain: " + SDL_GetError());
        }
        SDL_SetAudioStreamGetCallback(_stream, &CbPedido, 0);
        Log.Info(string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"Áudio: entrada {taxaEntrada} Hz S16 estéreo, volume {volume:0.##}, ganho {SDL_GetAudioStreamGain(_stream):0.##}"));
    }

    public bool Tocando { get; private set; }

    public long Faltas => Interlocked.Read(ref _faltas);

    public double MsFaltando => Interlocked.Read(ref _bytesFaltando) / (4.0 * _taxa) * 1000;

    /// <summary>Áudio na fila, em ms da taxa de entrada.</summary>
    public double FilaMs => SDL_GetAudioStreamQueued(_stream) / (4.0 * _taxa) * 1000;

    public void Enviar(ReadOnlySpan<short> amostras)
    {
        if (amostras.IsEmpty)
        {
            return;
        }
        fixed (short* p = amostras)
        {
            SDL_PutAudioStreamData(_stream, (nint)p, amostras.Length * sizeof(short));
        }
    }

    private short[] _silencio = [];

    /// <summary>Põe <paramref name="amostras"/> pares estéreo de silêncio na fila (rewind e N× são mudos, §6.4).</summary>
    public void EnviarSilencio(int amostras)
    {
        if (_silencio.Length < amostras * 2)
        {
            _silencio = new short[amostras * 2];
        }
        Enviar(_silencio.AsSpan(0, amostras * 2));
    }

    /// <summary>
    /// Enche a fila com <paramref name="silencioMs"/> de silêncio e liga o dispositivo. Feito antes do laço:
    /// ligar o dispositivo trava a thread por centenas de ms no WASAPI, e isso não pode cair no meio do jogo.
    /// </summary>
    public void Iniciar(double silencioMs)
    {
        var amostras = (int)(silencioMs / 1000 * _taxa);
        Enviar(new short[amostras * 2]);
        SDL_ResumeAudioStreamDevice(_stream);
        Tocando = true;
    }

    /// <summary>Zera e liga a contagem de faltas (depois do aquecimento). Devolve as faltas de antes.</summary>
    public long ComecarContagem()
    {
        var antes = Interlocked.Exchange(ref _faltas, 0);
        Interlocked.Exchange(ref _bytesFaltando, 0);
        return antes;
    }

    public void DefinirRazao(double razao) => SDL_SetAudioStreamFrequencyRatio(_stream, (float)razao);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void CbPedido(nint dadosUsuario, SDL_AudioStream* stream, int adicional, int total)
    {
        if (adicional > 0)
        {
            Interlocked.Increment(ref _faltas);
            Interlocked.Add(ref _bytesFaltando, adicional);
        }
    }

    public void Dispose()
    {
        SDL_DestroyAudioStream(_stream);
    }
}
