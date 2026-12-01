using System;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace VictoryInput
{
    // Load only the absolute, checksum-verified SDK DLL supplied by the launcher.
    internal sealed class VirtualGamepad : IDisposable
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr LoadLibraryEx(string path, IntPtr reserved, uint flags);
        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true, SetLastError = true)]
        static extern IntPtr GetProcAddress(IntPtr module, string name);
        [DllImport("kernel32.dll")] static extern bool FreeLibrary(IntPtr module);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate IntPtr Allocate();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate uint Connect(IntPtr client);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void Release(IntPtr handle);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate uint Target(IntPtr client, IntPtr pad);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate uint Send(IntPtr client, IntPtr pad, PadReport report);

        IntPtr module, client, pad;
        bool connected, attached;
        Release freeClient, disconnect, freePad;
        Target remove;
        Send send;
        PadReport previous;
        bool sent;

        T Export<T>(string name) where T : class
        {
            IntPtr function = GetProcAddress(module, name);
            if (function == IntPtr.Zero) throw new EntryPointNotFoundException(name);
            return Marshal.GetDelegateForFunctionPointer(function, typeof(T)) as T;
        }
        const uint Success = 0x20000000;
        static void Check(uint result, string action)
        {
            if (result != Success) throw new InvalidOperationException(action + " returned 0x" + result.ToString("X8"));
        }

        public VirtualGamepad(string library)
        {
            try
            {
                // LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR | LOAD_LIBRARY_SEARCH_SYSTEM32
                module = LoadLibraryEx(library, IntPtr.Zero, 0x100 | 0x800);
                if (module == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), "Cannot load the ViGEm client");
                var allocate = Export<Allocate>("vigem_alloc");
                var connect = Export<Connect>("vigem_connect");
                var allocatePad = Export<Allocate>("vigem_target_x360_alloc");
                var attach = Export<Target>("vigem_target_add");
                freeClient = Export<Release>("vigem_free");
                disconnect = Export<Release>("vigem_disconnect");
                freePad = Export<Release>("vigem_target_free");
                remove = Export<Target>("vigem_target_remove");
                send = Export<Send>("vigem_target_x360_update");
                client = allocate();
                if (client == IntPtr.Zero) throw new OutOfMemoryException("Cannot allocate the ViGEm client.");
                Check(connect(client), "vigem_connect");
                connected = true;
                pad = allocatePad();
                if (pad == IntPtr.Zero) throw new OutOfMemoryException("Cannot allocate a virtual Xbox 360 gamepad.");
                Check(attach(client, pad), "vigem_target_add");
                attached = true;
                Set(new PadReport());
            }
            catch { Dispose(); throw; }
        }

        public void Set(PadReport state)
        {
            if (sent && previous.Equals(state)) return;
            Check(send(client, pad, state), "vigem_target_x360_update");
            previous = state;
            sent = true;
        }

        public void Dispose()
        {
            if (attached)
            {
                uint reset = send(client, pad, new PadReport());
                uint result = remove(client, pad);
                if (reset != Success || result != Success)
                    Console.Error.WriteLine("ViGEm cleanup reset=0x{0:X8} remove=0x{1:X8}", reset, result);
                attached = false;
            }
            if (pad != IntPtr.Zero) { freePad(pad); pad = IntPtr.Zero; }
            if (connected) { disconnect(client); connected = false; }
            if (client != IntPtr.Zero) { freeClient(client); client = IntPtr.Zero; }
            if (module != IntPtr.Zero) { FreeLibrary(module); module = IntPtr.Zero; }
        }
    }
}
