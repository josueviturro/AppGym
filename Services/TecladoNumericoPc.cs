using Microsoft.UI.Dispatching;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace AppGym
{
    // Teclado numérico de la PC (el bloque de números de la derecha de un teclado,
    // o un numpad USB suelto) usado como teclado de la puerta.
    //
    // Mientras está activo, las teclas del bloque numérico van SOLO a LyonFit: no
    // escriben en ninguna otra ventana, aunque LyonFit esté minimizado. Los números
    // de arriba de las letras y el resto del teclado siguen funcionando normal. Al
    // desactivarlo (o al cerrar LyonFit) el bloque numérico vuelve a ser normal.
    //
    // Windows no permite bloquear "un teclado en particular" (la prueba mostró que
    // si se frena la tecla, Windows ya no informa de qué teclado vino), así que se
    // distinguen las TECLAS: las del bloque numérico tienen códigos propios, con o
    // sin Bloq Num.
    //
    //   0-9            número
    //   Enter  o  +    ingresar
    //   Supr/. o  -    borrar el último número
    //   *      o  /    borrar todo
    //
    // Igual que en el ESP32: mínimo 6 dígitos, máximo 10, y lo tipeado se borra
    // solo a los 10 segundos sin tocar nada.
    public sealed class TecladoNumericoPc : IDisposable
    {
        private const int LargoMinimo = 6;
        private const int LargoMaximo = 10;
        private static readonly TimeSpan BorrarTras = TimeSpan.FromSeconds(10);

        private enum Accion { Ninguna, Numero, Ingresar, BorrarUno, BorrarTodo }

        private readonly DispatcherQueue _ui;
        private readonly DispatcherQueueTimer _timerBorrar;
        private readonly HookProc _proc; // referencia viva: si el GC lo junta, Windows llama a basura
        private readonly HashSet<uint> _apretadas = new();
        private IntPtr _hook;
        private string _tipeado = "";

        // Lo que lleva tipeado ("" = se borró).
        public event Action<string>? TecleoCambiado;

        // DNI completo ingresado (ya con el largo mínimo).
        public event Action<string>? DniIngresado;

        // Se apretó Enter con menos de 6 dígitos.
        public event Action? DniIncompleto;

        public bool Activo => _hook != IntPtr.Zero;

        public TecladoNumericoPc(DispatcherQueue ui)
        {
            _ui = ui;
            _proc = AlTeclear;
            _timerBorrar = ui.CreateTimer();
            _timerBorrar.Interval = BorrarTras;
            _timerBorrar.IsRepeating = false;
            _timerBorrar.Tick += (_, _) => Cambiar("");
        }

        // Tiene que llamarse desde el hilo de la interfaz (que tiene el bucle de
        // mensajes donde Windows entrega el gancho).
        public bool Activar()
        {
            if (_hook != IntPtr.Zero) return true;
            using var proceso = Process.GetCurrentProcess();
            using var modulo = proceso.MainModule;
            _hook = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(modulo?.ModuleName), 0);
            if (_hook == IntPtr.Zero)
            {
                Logger.Error($"[Teclado numérico] No se pudo activar (error {Marshal.GetLastWin32Error()}).");
                return false;
            }
            Logger.Info("[Teclado numérico] Activo: el bloque numérico es ahora el teclado de la puerta.");
            return true;
        }

        public void Desactivar()
        {
            if (_hook == IntPtr.Zero) return;
            UnhookWindowsHookEx(_hook);
            _hook = IntPtr.Zero;
            _apretadas.Clear();
            _timerBorrar.Stop();
            if (_tipeado.Length > 0) Cambiar("");
            Logger.Info("[Teclado numérico] Desactivado: el bloque numérico vuelve a funcionar normal.");
        }

        // Windows llama acá con CADA tecla de la PC, antes que a cualquier ventana.
        // Tiene que contestar rápido: lo que hace falta procesar se deja en cola.
        private IntPtr AlTeclear(int codigo, IntPtr mensaje, IntPtr datos)
        {
            if (codigo >= 0)
            {
                var tecla = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(datos);
                // Las teclas inyectadas por programas (SendInput) no se tocan.
                if ((tecla.flags & LLKHF_INJECTED) == 0)
                {
                    var (accion, numero) = Clasificar(tecla.scanCode, (tecla.flags & LLKHF_EXTENDED) != 0);
                    if (accion != Accion.Ninguna)
                    {
                        var abajo = mensaje == WM_KEYDOWN || mensaje == WM_SYSKEYDOWN;
                        var clave = tecla.scanCode | ((tecla.flags & LLKHF_EXTENDED) << 16);
                        if (abajo)
                        {
                            // Mantener apretada una tecla repite el "abajo": se cuenta una sola vez.
                            if (_apretadas.Add(clave)) _ui.TryEnqueue(() => Procesar(accion, numero));
                        }
                        else
                        {
                            _apretadas.Remove(clave);
                        }
                        return (IntPtr)1; // no le llega a ninguna otra ventana
                    }
                }
            }
            return CallNextHookEx(IntPtr.Zero, codigo, mensaje, datos);
        }

        // Teclas del bloque numérico por su código físico (scan code), así funcionan
        // igual con Bloq Num prendido o apagado. "extendida" distingue, por ejemplo,
        // el Enter del bloque numérico del Enter grande.
        private static (Accion, char) Clasificar(uint scan, bool extendida)
        {
            if (extendida)
            {
                return scan switch
                {
                    0x1C => (Accion.Ingresar, '\0'),   // Enter del bloque numérico
                    0x35 => (Accion.BorrarTodo, '\0'), // /
                    _ => (Accion.Ninguna, '\0'),
                };
            }
            return scan switch
            {
                0x52 => (Accion.Numero, '0'),
                0x4F => (Accion.Numero, '1'),
                0x50 => (Accion.Numero, '2'),
                0x51 => (Accion.Numero, '3'),
                0x4B => (Accion.Numero, '4'),
                0x4C => (Accion.Numero, '5'),
                0x4D => (Accion.Numero, '6'),
                0x47 => (Accion.Numero, '7'),
                0x48 => (Accion.Numero, '8'),
                0x49 => (Accion.Numero, '9'),
                0x4E => (Accion.Ingresar, '\0'),   // +
                0x53 => (Accion.BorrarUno, '\0'),  // Supr / .
                0x4A => (Accion.BorrarUno, '\0'),  // -
                0x37 => (Accion.BorrarTodo, '\0'), // *
                _ => (Accion.Ninguna, '\0'),
            };
        }

        private void Procesar(Accion accion, char numero)
        {
            if (_hook == IntPtr.Zero) return;
            switch (accion)
            {
                case Accion.Numero:
                    if (_tipeado.Length < LargoMaximo) Cambiar(_tipeado + numero);
                    break;
                case Accion.BorrarUno:
                    if (_tipeado.Length > 0) Cambiar(_tipeado[..^1]);
                    break;
                case Accion.BorrarTodo:
                    Cambiar("");
                    break;
                case Accion.Ingresar:
                    var dni = _tipeado;
                    _tipeado = "";
                    _timerBorrar.Stop();
                    if (dni.Length >= LargoMinimo)
                    {
                        DniIngresado?.Invoke(dni);
                    }
                    else
                    {
                        TecleoCambiado?.Invoke("");
                        if (dni.Length > 0) DniIncompleto?.Invoke();
                    }
                    break;
            }
        }

        private void Cambiar(string tipeado)
        {
            _tipeado = tipeado;
            _timerBorrar.Stop();
            if (tipeado.Length > 0) _timerBorrar.Start();
            TecleoCambiado?.Invoke(tipeado);
        }

        public void Dispose() => Desactivar();

        // ----- Windows -----
        private const int WH_KEYBOARD_LL = 13;
        private static readonly IntPtr WM_KEYDOWN = (IntPtr)0x0100;
        private static readonly IntPtr WM_SYSKEYDOWN = (IntPtr)0x0104;
        private const uint LLKHF_EXTENDED = 0x01;
        private const uint LLKHF_INJECTED = 0x10;

        private delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        private struct KBDLLHOOKSTRUCT
        {
            public uint vkCode;
            public uint scanCode;
            public uint flags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int idHook, HookProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll")]
        private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr GetModuleHandle(string? lpModuleName);
    }
}
