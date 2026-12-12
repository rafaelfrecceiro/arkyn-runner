// SPDX-License-Identifier: GPL-2.0-or-later
using System.Runtime.InteropServices;

namespace Arkyn.Runner.Conquistas;

internal static unsafe class Rcheevos
{
    private const string Dll = "rcheevos.dll";

    [StructLayout(LayoutKind.Sequential)]
    public struct PedidoHttp
    {
        public nint Url, Dados, Tipo;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RespostaHttp
    {
        public byte* Corpo;
        public nuint Tamanho;
        public int Status;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Evento
    {
        public uint Tipo;
        public Conquista* Conquista;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Conquista
    {
        public nint Titulo, Descricao;
        public fixed byte Insignia[8];
        public fixed byte Progresso[24];
        public float Medido;
        public uint Id, Pontos;
        public long Data;
        public byte Estado, Categoria, Grupo, Desbloqueada;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Lista
    {
        public Grupo* Grupos;
        public uint Quantidade;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Grupo
    {
        public Conquista** Conquistas;
        public uint Quantidade;
        public nint Rotulo;
        public uint Subconjunto;
        public byte Tipo;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Regioes
    {
        public fixed ulong Dados[32];
        public fixed ulong Tamanhos[32];
        public nuint Total;
        public uint Quantidade;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Mapa
    {
        public Descritor* Regioes;
        public uint Quantidade;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Descritor
    {
        public ulong Flags;
        public nint Ponteiro;
        public nuint Deslocamento, Inicio, Selecao, Desconexao, Tamanho;
        public nint Espaco;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Memoria
    {
        public nint Ponteiro;
        public nuint Tamanho;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate uint LerMemoria(uint endereco, byte* destino, uint tamanho, nint cliente);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate void Solicitar(PedidoHttp* pedido, delegate* unmanaged[Cdecl]<RespostaHttp*, nint, void> resposta, nint dados, nint cliente);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate void Conclusao(int resultado, nint erro, nint cliente, nint dados);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate void ReceberEvento(Evento* evento, nint cliente);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate void MemoriaNucleo(uint tipo, Memoria* memoria);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern nint rc_client_create(LerMemoria ler, Solicitar solicitar);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void rc_client_destroy(nint cliente);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void rc_client_set_hardcore_enabled(nint cliente, int habilitado);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void rc_client_set_allow_background_memory_reads(nint cliente, int habilitado);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void rc_client_set_event_handler(nint cliente, ReceberEvento evento);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern nint rc_client_begin_login_with_token(nint cliente, [MarshalAs(UnmanagedType.LPUTF8Str)] string usuario,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string token, Conclusao fim, nint dados);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern nint rc_client_begin_load_game(nint cliente, [MarshalAs(UnmanagedType.LPUTF8Str)] string hash, Conclusao fim, nint dados);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void rc_client_do_frame(nint cliente);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void rc_client_idle(nint cliente);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void rc_client_reset(nint cliente);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern Lista* rc_client_create_achievement_list(nint cliente, int categoria, int agrupamento);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void rc_client_destroy_achievement_list(Lista* lista);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int rc_libretro_memory_init(Regioes* regioes, Mapa* mapa, MemoriaNucleo memoria, uint console);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern uint rc_libretro_memory_read(Regioes* regioes, uint endereco, byte* destino, uint tamanho);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int rc_hash_generate_from_buffer(byte* hash, uint console, byte* bytes, nuint tamanho);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int rc_hash_generate_from_file(byte* hash, uint console, [MarshalAs(UnmanagedType.LPUTF8Str)] string caminho);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void rc_hash_init_default_cdreader();
}