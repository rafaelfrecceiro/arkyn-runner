// SPDX-License-Identifier: GPL-2.0-or-later
using System.Runtime.InteropServices;

namespace Arkyn.Runner.Video;

/// <summary>
/// (T-193, bancada) O mínimo de COM do D3D11 que a bancada usa, por índice de vtable (d3d11.h), sem pacote: views
/// sobre as texturas da SDL, consultas de timestamp e a leitura da textura-alvo. Os índices contam os 3 métodos do
/// IUnknown e, no contexto e nas texturas, os 4 do ID3D11DeviceChild.
/// </summary>
internal static unsafe class D3D11
{
    // ID3D11Device
    private const int CreateTexture2D = 5;
    private const int CreateShaderResourceView = 7;
    private const int CreateRenderTargetView = 9;
    private const int CreateQuery = 24;
    private const int GetImmediateContext = 40;

    // ID3D11DeviceContext
    private const int Map = 14;
    private const int Unmap = 15;
    private const int Begin = 27;
    private const int End = 28;
    private const int GetData = 29;
    private const int CopyResource = 47;
    private const int Flush = 111;

    // ID3D11Texture2D
    private const int GetDesc = 10;

    public const uint QueryTimestamp = 2;
    public const uint QueryTimestampDisjoint = 3;

    private static void* Metodo(nint obj, int indice) => (*(void***)obj)[indice];

    public static void Liberar(ref nint obj)
    {
        if (obj != 0)
        {
            ((delegate* unmanaged<nint, uint>)Metodo(obj, 2))(obj);
            obj = 0;
        }
    }

    public static nint ContextoImediato(nint dispositivo)
    {
        nint ctx;
        ((delegate* unmanaged<nint, nint*, void>)Metodo(dispositivo, GetImmediateContext))(dispositivo, &ctx);
        return ctx; // com referência: liberar no fim
    }

    public static DescTextura2D Descricao(nint textura)
    {
        DescTextura2D d;
        ((delegate* unmanaged<nint, DescTextura2D*, void>)Metodo(textura, GetDesc))(textura, &d);
        return d;
    }

    /// <summary>
    /// SRV de leitura da textura. A SDL cria as de 8 bits por canal com formato TYPELESS (para a view sRGB); aqui a view
    /// é a UNORM (<see cref="FormatoDaView"/>).
    /// </summary>
    public static nint CriarSrv(nint dispositivo, nint textura)
    {
        var desc = new DescSrv { Formato = FormatoDaView(Descricao(textura).Formato), Dimensao = 4 /* TEXTURE2D */, MipMaisDetalhado = 0, Mips = 1 };
        nint srv;
        Hr(((delegate* unmanaged<nint, nint, DescSrv*, nint*, int>)Metodo(dispositivo, CreateShaderResourceView))(dispositivo, textura, &desc, &srv), "CreateShaderResourceView");
        return srv;
    }

    public static nint CriarRtv(nint dispositivo, nint textura)
    {
        var desc = new DescRtv { Formato = FormatoDaView(Descricao(textura).Formato), Dimensao = 4 /* TEXTURE2D */ };
        nint rtv;
        Hr(((delegate* unmanaged<nint, nint, DescRtv*, nint*, int>)Metodo(dispositivo, CreateRenderTargetView))(dispositivo, textura, &desc, &rtv), "CreateRenderTargetView");
        return rtv;
    }

    public static nint CriarConsulta(nint dispositivo, uint tipo)
    {
        var desc = new DescConsulta { Tipo = tipo };
        nint q;
        Hr(((delegate* unmanaged<nint, DescConsulta*, nint*, int>)Metodo(dispositivo, CreateQuery))(dispositivo, &desc, &q), "CreateQuery");
        return q;
    }

    public static void Comecar(nint ctx, nint consulta) => ((delegate* unmanaged<nint, nint, void>)Metodo(ctx, Begin))(ctx, consulta);

    public static void Terminar(nint ctx, nint consulta) => ((delegate* unmanaged<nint, nint, void>)Metodo(ctx, End))(ctx, consulta);

    /// <summary>Verdadeiro = o dado chegou (S_OK); falso = ainda não (S_FALSE). Não força o flush.</summary>
    public static bool LerDado<T>(nint ctx, nint consulta, out T dado) where T : unmanaged
    {
        T d;
        var hr = ((delegate* unmanaged<nint, nint, void*, uint, uint, int>)Metodo(ctx, GetData))(ctx, consulta, &d, (uint)sizeof(T), 1 /* DONOTFLUSH */);
        dado = d;
        return hr == 0;
    }

    /// <summary>Textura de leitura pela CPU do mesmo tamanho e formato (a leitura do quadro "como na tela").</summary>
    public static nint CriarTexturaLeitura(nint dispositivo, nint origem)
    {
        var d = Descricao(origem);
        d.Uso = 3; // STAGING
        d.Ligacoes = 0;
        d.AcessoCpu = 0x20000; // READ
        d.Outros = 0;
        nint t;
        Hr(((delegate* unmanaged<nint, DescTextura2D*, void*, nint*, int>)Metodo(dispositivo, CreateTexture2D))(dispositivo, &d, null, &t), "CreateTexture2D(staging)");
        return t;
    }

    /// <summary>Manda à GPU o que o contexto acumulou (sem present, as consultas não andam).</summary>
    public static void Descarregar(nint ctx) => ((delegate* unmanaged<nint, void>)Metodo(ctx, Flush))(ctx);

    public static void Copiar(nint ctx, nint destino, nint origem) => ((delegate* unmanaged<nint, nint, nint, void>)Metodo(ctx, CopyResource))(ctx, destino, origem);

    public static Mapeado Mapear(nint ctx, nint textura)
    {
        Mapeado m;
        Hr(((delegate* unmanaged<nint, nint, uint, uint, uint, Mapeado*, int>)Metodo(ctx, Map))(ctx, textura, 0, 1 /* READ */, 0, &m), "Map");
        return m;
    }

    public static void Desmapear(nint ctx, nint textura) => ((delegate* unmanaged<nint, nint, uint, void>)Metodo(ctx, Unmap))(ctx, textura, 0);

    // (T-199) D3D11.1: um estado de contexto próprio para a librashader.
    private const int QueryInterface = 0;
    private const int GetFeatureLevel = 37;
    private const int GetCreationFlags = 38;
    private const int CreateDeviceContextState = 47; // ID3D11Device1 (depois dos 43 do ID3D11Device)
    private const int SwapDeviceContextState = 131; // ID3D11DeviceContext1 (depois dos 115 do ID3D11DeviceContext)
    private static readonly Guid IidDevice = new("db6f6ddb-ac77-4e88-8253-819df9bbf140");
    private static readonly Guid IidDevice1 = new("a04bfb29-08ef-43d6-a49c-a9bdbdcbe686");
    private static readonly Guid IidContext1 = new("bb2c6faa-b5fb-4082-8e6b-388b8cfa90e1");

    /// <summary>QueryInterface; 0 se o objeto não tem a interface.</summary>
    public static nint Consultar(nint obj, Guid iid)
    {
        nint r;
        var hr = ((delegate* unmanaged<nint, Guid*, nint*, int>)Metodo(obj, QueryInterface))(obj, &iid, &r);
        return hr < 0 ? 0 : r;
    }

    /// <summary>
    /// (T-199) Um <c>ID3DDeviceContextState</c> novo (estado padrão do D3D11) no nível do dispositivo: a librashader roda
    /// nele e o estado da SDL (input layout, shaders, buffers, alvos, viewport) fica intacto no dela. Sem isso, a SDL
    /// desenhava preto depois da cadeia (ela guarda parte do estado só uma vez, na criação do renderer). Devolve também
    /// o <c>ID3D11DeviceContext1</c> do contexto imediato (com referência: liberar os dois no fim).
    /// </summary>
    public static (nint Estado, nint Contexto1) CriarEstadoProprio(nint dispositivo, nint contexto)
    {
        var dispositivo1 = Consultar(dispositivo, IidDevice1);
        if (dispositivo1 == 0)
        {
            throw new InvalidOperationException("D3D11: o dispositivo não tem ID3D11Device1 (D3D11.1).");
        }
        try
        {
            var nivel = ((delegate* unmanaged<nint, uint>)Metodo(dispositivo, GetFeatureLevel))(dispositivo);
            // Dispositivo criado com D3D11_CREATE_DEVICE_SINGLETHREADED (0x1) pede o estado também single-threaded
            // (D3D11_1_CREATE_DEVICE_CONTEXT_STATE_SINGLETHREADED); sem isso, E_INVALIDARG.
            var flags = ((delegate* unmanaged<nint, uint>)Metodo(dispositivo, GetCreationFlags))(dispositivo) & 0x1;
            var iid = IidDevice;
            uint escolhido;
            nint estado;
            Hr(((delegate* unmanaged<nint, uint, uint*, uint, uint, Guid*, uint*, nint*, int>)Metodo(dispositivo1, CreateDeviceContextState))(
                dispositivo1, flags, &nivel, 1, 7 /* D3D11_SDK_VERSION */, &iid, &escolhido, &estado), $"CreateDeviceContextState (nível 0x{nivel:X}, flags 0x{flags:X})");
            var contexto1 = Consultar(contexto, IidContext1);
            if (contexto1 == 0)
            {
                Liberar(ref estado);
                throw new InvalidOperationException("D3D11: o contexto não tem ID3D11DeviceContext1 (D3D11.1).");
            }
            return (estado, contexto1);
        }
        finally
        {
            Liberar(ref dispositivo1);
        }
    }

    /// <summary>Põe <paramref name="estado"/> no contexto e devolve o que estava (com referência: liberar depois de voltar).</summary>
    public static nint TrocarEstado(nint contexto1, nint estado)
    {
        nint anterior;
        ((delegate* unmanaged<nint, nint, nint*, void>)Metodo(contexto1, SwapDeviceContextState))(contexto1, estado, &anterior);
        return anterior;
    }

    /// <summary>TYPELESS → UNORM nos formatos de 8 bits por canal; os outros ficam (B5G6R5, B5G5R5A1).</summary>
    internal static uint FormatoDaView(uint formato) => formato switch
    {
        27 => 28, // R8G8B8A8_TYPELESS → UNORM
        90 => 87, // B8G8R8A8_TYPELESS → UNORM
        92 => 88, // B8G8R8X8_TYPELESS → UNORM
        _ => formato,
    };

    private static void Hr(int hr, string onde)
    {
        if (hr < 0)
        {
            throw new InvalidOperationException($"D3D11 {onde}: HRESULT 0x{hr:X8}");
        }
    }
}

[StructLayout(LayoutKind.Sequential)]
internal struct DescTextura2D
{
    public uint Largura;
    public uint Altura;
    public uint Mips;
    public uint Camadas;
    public uint Formato;
    public uint Amostras;
    public uint QualidadeAmostras;
    public uint Uso;
    public uint Ligacoes;
    public uint AcessoCpu;
    public uint Outros;
}

[StructLayout(LayoutKind.Sequential)]
internal struct DescSrv
{
    public uint Formato;
    public uint Dimensao;
    public uint MipMaisDetalhado;
    public uint Mips;
    private readonly uint _r1;
    private readonly uint _r2;
}

[StructLayout(LayoutKind.Sequential)]
internal struct DescRtv
{
    public uint Formato;
    public uint Dimensao;
    public uint Mip;
    private readonly uint _r1;
    private readonly uint _r2;
}

[StructLayout(LayoutKind.Sequential)]
internal struct DescConsulta
{
    public uint Tipo;
    public uint Outros;
}

/// <summary><c>D3D11_QUERY_DATA_TIMESTAMP_DISJOINT</c>.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct DadoDisjunto
{
    public ulong Frequencia;
    public int Disjunto;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct Mapeado
{
    public byte* Dados;
    public uint Linha;
    public uint Fatia;
}
