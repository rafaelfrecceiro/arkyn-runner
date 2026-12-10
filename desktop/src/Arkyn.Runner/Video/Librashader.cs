// SPDX-License-Identifier: GPL-2.0-or-later
using System.Runtime.InteropServices;

namespace Arkyn.Runner.Video;

/// <summary>
/// (T-193 → T-199, ADR-020) A API C da librashader 0.12.0 (<c>librashader.h</c>, <c>LIBRASHADER_CURRENT_VERSION</c> 5,
/// ABI 2), carregada de um caminho explícito por <see cref="NativeLibrary"/>: sem DLL, o Runner nem a procura. Só o que
/// o Runner usa: presets e a cadeia D3D11 (a cadeia OpenGL da bancada fica em <c>Spike/Video/LibrashaderGl.cs</c>).
/// Todas as funções devolvem <c>libra_error_t</c> (nulo = ok).
/// </summary>
internal sealed unsafe partial class Librashader : IDisposable
{
    /// <summary>A ABI que este código conhece (a do <c>librashader.h</c> da 0.12.0).</summary>
    public const nuint VersaoAbi = 2;

    /// <summary>A API mínima: as funções usadas aqui existem desde a 5.</summary>
    public const nuint VersaoApi = 5;

    private readonly nint _dll;
    private readonly delegate* unmanaged<nuint> _abi;
    private readonly delegate* unmanaged<nuint> _api;
    private readonly delegate* unmanaged<byte*, nint*, nint> _presetCreate;
    private readonly delegate* unmanaged<nint*, nint> _presetFree;
    private readonly delegate* unmanaged<nint*, byte*, float, nint> _presetSetParam;
    private readonly delegate* unmanaged<nint*, byte*, float*, nint> _presetGetParam;
    private readonly delegate* unmanaged<nint, byte**, int> _errorWrite;
    private readonly delegate* unmanaged<byte**, int> _errorFreeString;
    private readonly delegate* unmanaged<nint*, int> _errorFree;
    private readonly delegate* unmanaged<nint*, nint, void*, nint*, nint> _d3d11Create;
    private readonly delegate* unmanaged<nint*, nint, nuint, nint, nint, Viewport*, float*, void*, nint> _d3d11Frame;
    private readonly delegate* unmanaged<nint*, byte*, float, nint> _d3d11SetParam;
    private readonly delegate* unmanaged<nint*, byte*, float*, nint> _d3d11GetParam;
    private readonly delegate* unmanaged<nint*, nint> _d3d11Free;

    private Librashader(nint dll)
    {
        _dll = dll;
        _abi = (delegate* unmanaged<nuint>)Exportada("libra_instance_abi_version");
        _api = (delegate* unmanaged<nuint>)Exportada("libra_instance_api_version");
        _presetCreate = (delegate* unmanaged<byte*, nint*, nint>)Exportada("libra_preset_create");
        _presetFree = (delegate* unmanaged<nint*, nint>)Exportada("libra_preset_free");
        _presetSetParam = (delegate* unmanaged<nint*, byte*, float, nint>)Exportada("libra_preset_set_param");
        _presetGetParam = (delegate* unmanaged<nint*, byte*, float*, nint>)Exportada("libra_preset_get_param");
        _errorWrite = (delegate* unmanaged<nint, byte**, int>)Exportada("libra_error_write");
        _errorFreeString = (delegate* unmanaged<byte**, int>)Exportada("libra_error_free_string");
        _errorFree = (delegate* unmanaged<nint*, int>)Exportada("libra_error_free");
        _d3d11Create = (delegate* unmanaged<nint*, nint, void*, nint*, nint>)Exportada("libra_d3d11_filter_chain_create");
        _d3d11Frame = (delegate* unmanaged<nint*, nint, nuint, nint, nint, Viewport*, float*, void*, nint>)Exportada("libra_d3d11_filter_chain_frame");
        _d3d11SetParam = (delegate* unmanaged<nint*, byte*, float, nint>)Exportada("libra_d3d11_filter_chain_set_param");
        _d3d11GetParam = (delegate* unmanaged<nint*, byte*, float*, nint>)Exportada("libra_d3d11_filter_chain_get_param");
        _d3d11Free = (delegate* unmanaged<nint*, nint>)Exportada("libra_d3d11_filter_chain_free");
    }

    /// <summary>Carrega a DLL do caminho dado. Falha (arquivo ausente, export faltando) = exceção com a causa.</summary>
    public static Librashader Carregar(string caminhoDll)
    {
        var dll = NativeLibrary.Load(Path.GetFullPath(caminhoDll));
        try
        {
            return new Librashader(dll);
        }
        catch
        {
            NativeLibrary.Free(dll);
            throw;
        }
    }

    /// <summary>
    /// (T-199) A carga do Runner: a DLL e as versões que este código conhece (ABI = 2, API ≥ 5). Qualquer falha vira
    /// <see cref="FalhaLibrashaderException"/> com a frase para o log (o vídeo cai no Nítido).
    /// </summary>
    public static Librashader CarregarConferida(string caminhoDll)
    {
        if (!File.Exists(caminhoDll))
        {
            throw new FalhaLibrashaderException($"{Path.GetFileName(caminhoDll)} não existe em {Path.GetDirectoryName(caminhoDll)}");
        }
        Librashader libra;
        try
        {
            libra = Carregar(caminhoDll);
        }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException)
        {
            throw new FalhaLibrashaderException($"{Path.GetFileName(caminhoDll)} não carregou: {ex.Message}");
        }
        if (libra.Abi != VersaoAbi || libra.Api < VersaoApi)
        {
            var (abi, api) = (libra.Abi, libra.Api);
            libra.Dispose();
            throw new FalhaLibrashaderException($"librashader com ABI {abi} e API {api}; o Runner pede ABI {VersaoAbi} e API ≥ {VersaoApi}");
        }
        return libra;
    }

    public nuint Abi => _abi();

    public nuint Api => _api();

    /// <summary>
    /// Lê um <c>.slangp</c> e aplica os parâmetros. A criação da cadeia invalida o preset (não liberar depois dela); sem
    /// cadeia, liberar com <see cref="LiberarPreset"/>.
    /// </summary>
    public nint CriarPreset(string caminho, IReadOnlyDictionary<string, float>? parametros = null)
    {
        nint preset;
        fixed (byte* p = Utf8(caminho))
        {
            Conferir(_presetCreate(p, &preset), "libra_preset_create " + caminho);
        }
        try
        {
            foreach (var (nome, valor) in parametros ?? new Dictionary<string, float>())
            {
                fixed (byte* p = Utf8(nome))
                {
                    Conferir(_presetSetParam(&preset, p, valor), $"libra_preset_set_param {nome}={valor}");
                }
            }
        }
        catch
        {
            LiberarPreset(ref preset);
            throw;
        }
        return preset;
    }

    /// <summary>O valor de um parâmetro como o preset o deixou (o <c>.slangp</c> ou o <c>#pragma parameter</c>).</summary>
    public float ParametroPreset(ref nint preset, string nome)
    {
        float valor;
        fixed (nint* p = &preset)
        fixed (byte* n = Utf8(nome))
        {
            Conferir(_presetGetParam(p, n, &valor), "libra_preset_get_param " + nome);
        }
        return valor;
    }

    public void LiberarPreset(ref nint preset)
    {
        fixed (nint* p = &preset)
        {
            _presetFree(p);
        }
    }

    /// <summary>Cadeia D3D11 no dispositivo dado (o da SDL). As opções nulas = padrão (cache de shaders ligado).</summary>
    public nint CriarCadeiaD3D11(ref nint preset, nint dispositivo)
    {
        nint cadeia;
        fixed (nint* p = &preset)
        {
            Conferir(_d3d11Create(p, dispositivo, null, &cadeia), "libra_d3d11_filter_chain_create");
        }
        return cadeia;
    }

    /// <summary>Um quadro: <paramref name="srv"/> (entrada) → <paramref name="rtv"/> (alvo), no contexto imediato.</summary>
    public void QuadroD3D11(ref nint cadeia, nint contexto, ulong numero, nint srv, nint rtv, Viewport viewport)
    {
        fixed (nint* c = &cadeia)
        {
            Conferir(_d3d11Frame(c, contexto, (nuint)numero, srv, rtv, &viewport, null, null), "libra_d3d11_filter_chain_frame");
        }
    }

    public void ParametroD3D11(ref nint cadeia, string nome, float valor)
    {
        fixed (nint* c = &cadeia)
        fixed (byte* p = Utf8(nome))
        {
            Conferir(_d3d11SetParam(c, p, valor), "libra_d3d11_filter_chain_set_param " + nome);
        }
    }

    /// <summary>O valor de um parâmetro na cadeia (o que o shader recebe).</summary>
    public float LerParametroD3D11(ref nint cadeia, string nome)
    {
        float valor;
        fixed (nint* c = &cadeia)
        fixed (byte* p = Utf8(nome))
        {
            Conferir(_d3d11GetParam(c, p, &valor), "libra_d3d11_filter_chain_get_param " + nome);
        }
        return valor;
    }

    public void LiberarCadeiaD3D11(ref nint cadeia)
    {
        fixed (nint* c = &cadeia)
        {
            _d3d11Free(c);
        }
    }

    public void Dispose() => NativeLibrary.Free(_dll);

    private nint Exportada(string nome) => NativeLibrary.GetExport(_dll, nome);

    private static byte[] Utf8(string texto) => System.Text.Encoding.UTF8.GetBytes(texto + "\0");

    /// <summary>Erro da librashader vira <see cref="FalhaLibrashaderException"/> com a mensagem dela (e o erro liberado).</summary>
    private void Conferir(nint erro, string onde)
    {
        if (erro == 0)
        {
            return;
        }
        string texto;
        byte* s = null;
        if (_errorWrite(erro, &s) == 0 && s != null)
        {
            texto = Marshal.PtrToStringUTF8((nint)s) ?? "?";
            _errorFreeString(&s);
        }
        else
        {
            texto = "(sem mensagem)";
        }
        _errorFree(&erro);
        throw new FalhaLibrashaderException($"{onde}: {texto}");
    }
}

/// <summary><c>libra_viewport_t</c>: x e y em float, largura e altura em uint32.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct Viewport
{
    public float X;
    public float Y;
    public uint Largura;
    public uint Altura;
}

internal sealed class FalhaLibrashaderException(string mensagem) : Exception(mensagem);
