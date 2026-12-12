// SPDX-License-Identifier: GPL-2.0-or-later
using System;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace Arkyn.Conquistas;

public static class VerificarAbi
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int HashRom([Out] byte[] hash, uint console, byte[] dados, nuint tamanho);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate uint LerMemoria(uint endereco, IntPtr buffer, uint tamanho, IntPtr cliente);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void PedirServidor(IntPtr pedido, IntPtr callback, IntPtr estado, IntPtr cliente);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr CriarCliente(LerMemoria ler, PedirServidor pedir);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void AjustarHardcore(IntPtr cliente, int habilitado);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int LerHardcore(IntPtr cliente);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void DestruirCliente(IntPtr cliente);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr AlocarRuntime();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int AtivarConquista(IntPtr runtime, uint id, [MarshalAs(UnmanagedType.LPUTF8Str)] string regra,
        IntPtr lua, int funcoesLua);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate uint EspiarMemoria(uint endereco, uint tamanho, IntPtr estado);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void EventoRuntime(IntPtr evento);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void ProcessarQuadro(IntPtr runtime, EventoRuntime evento, EspiarMemoria memoria, IntPtr estado, IntPtr lua);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void DestruirRuntime(IntPtr runtime);

    [StructLayout(LayoutKind.Sequential)]
    private struct Evento
    {
        public uint Id;
        public int Valor;
        public byte Tipo;
    }

    public static void Executar(string caminho)
    {
        var dll = NativeLibrary.Load(caminho);
        try
        {
            var rom = new byte[16 + 16_384];
            rom[0] = (byte)'N';
            rom[1] = (byte)'E';
            rom[2] = (byte)'S';
            rom[3] = 0x1A;
            rom[4] = 1;
            rom[16] = 0x42;
            var hash = new byte[33];
            var esperado = Convert.ToHexString(MD5.HashData(rom.AsSpan(16))).ToLowerInvariant();
            const uint nes = 7; // RC_CONSOLE_NINTENDO em rc_consoles.h
            if (Exportar<HashRom>("rc_hash_generate_from_buffer")(hash, nes, rom, (nuint)rom.Length) != 1
                || Encoding.ASCII.GetString(hash, 0, 32) != esperado)
            {
                throw new InvalidOperationException("O hash do NES sintético não confere.");
            }

            LerMemoria ler = (_, _, _, _) => 0;
            var pedidos = 0;
            PedirServidor pedir = (_, _, _, _) => pedidos++;
            var cliente = Exportar<CriarCliente>("rc_client_create")(ler, pedir);
            if (cliente == IntPtr.Zero)
            {
                throw new InvalidOperationException("O rc_client não pôde ser criado.");
            }
            try
            {
                Exportar<AjustarHardcore>("rc_client_set_hardcore_enabled")(cliente, 0);
                if (Exportar<LerHardcore>("rc_client_get_hardcore_enabled")(cliente) != 0 || pedidos != 0)
                {
                    throw new InvalidOperationException("O cliente não entrou em softcore local.");
                }
            }
            finally
            {
                Exportar<DestruirCliente>("rc_client_destroy")(cliente);
                GC.KeepAlive(ler);
                GC.KeepAlive(pedir);
            }

            var runtime = Exportar<AlocarRuntime>("rc_runtime_alloc")();
            if (runtime == IntPtr.Zero)
            {
                throw new InvalidOperationException("O runtime não pôde ser criado.");
            }
            try
            {
                const uint id = 7;
                const byte desbloqueio = 3; // RC_RUNTIME_EVENT_ACHIEVEMENT_TRIGGERED em rc_runtime.h
                if (Exportar<AtivarConquista>("rc_runtime_activate_achievement")(runtime, id, "0xH0000=1", IntPtr.Zero, 0) != 0)
                {
                    throw new InvalidOperationException("O rcheevos recusou a regra sintética.");
                }
                uint valor = 0;
                var desbloqueios = 0;
                EspiarMemoria espiar = (endereco, tamanho, _) => endereco == 0 && tamanho == 1 ? valor : 0;
                EventoRuntime evento = ponteiro =>
                {
                    var e = Marshal.PtrToStructure<Evento>(ponteiro);
                    if (e.Id == id && e.Tipo == desbloqueio)
                    {
                        desbloqueios++;
                    }
                };
                var quadro = Exportar<ProcessarQuadro>("rc_runtime_do_frame");
                quadro(runtime, evento, espiar, IntPtr.Zero, IntPtr.Zero);
                valor = 1;
                quadro(runtime, evento, espiar, IntPtr.Zero, IntPtr.Zero);
                quadro(runtime, evento, espiar, IntPtr.Zero, IntPtr.Zero);
                if (desbloqueios != 1)
                {
                    throw new InvalidOperationException($"Esperava um desbloqueio sintético, recebi {desbloqueios}.");
                }
                Console.WriteLine("rcheevos x64: hash NES, cliente softcore e um desbloqueio por leitura de memória conferidos pelo .NET.");
            }
            finally
            {
                Exportar<DestruirRuntime>("rc_runtime_destroy")(runtime);
            }
        }
        finally
        {
            NativeLibrary.Free(dll);
        }

        T Exportar<T>(string nome) where T : Delegate =>
            Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(dll, nome));
    }
}
