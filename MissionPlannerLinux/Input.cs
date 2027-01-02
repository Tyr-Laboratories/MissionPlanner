using System;
using System.Collections.Concurrent;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace MissionPlannerLinux
{
    // SDL's events as the messages that the forms know.
    sealed class Input
    {
        int buttons;
        Point? moved;
        ushort modifiers;

        // The forms post a click to the control that it is on. It can move the focus or open a dialog, and what
        // comes after it is for that. So each waits here until the forms are done with the one before.
        readonly ConcurrentQueue<Action> waiting = new ConcurrentQueue<Action>();
        int count;

        void Next(Action input)
        {
            waiting.Enqueue(input);
            if (Interlocked.Increment(ref count) == 1)
                Planner.Post(Handle);
        }

        void Handle()
        {
            try
            {
                if (waiting.TryDequeue(out var input))
                    input();
            }
            finally
            {
                // behind what the input has posted
                Planner.Post(() =>
                {
                    if (Interlocked.Decrement(ref count) > 0)
                        Handle();
                });
            }
        }

        public unsafe void Take(in Sdl.Event e, Size window)
        {
            // dragged out of the window, the mouse stays at its edge
            Point At(in Sdl.Event at) => new Point(Math.Clamp(at.X, 0, window.Width - 1), Math.Clamp(at.Y, 0, window.Height - 1));

            switch (e.Type)
            {
                case Sdl.MouseMotion:
                    moved = At(e);
                    break;
                case Sdl.MouseDown:
                case Sdl.MouseUp:
                    Button(e, At(e));
                    break;
                case Sdl.MouseWheel:
                    Move();
                    var turned = (int) Math.Round(e.WheelY * 120);
                    Mouse(Msg.WM_MOUSEWHEEL, (IntPtr) (turned << 16 | buttons), Point.Empty);
                    break;
                case Sdl.KeyDown:
                case Sdl.KeyUp:
                    modifiers = e.Modifiers;
                    Key(e);
                    break;
                // a key with Ctrl or Alt is a command, and SDL can have a letter for it all the same
                case Sdl.TextInput when (modifiers & (Sdl.ModControl | Sdl.ModAlt)) == 0:
                    fixed (byte* text = e.Text)
                        foreach (var letter in Marshal.PtrToStringUTF8((IntPtr) text))
                            Keyboard(Msg.WM_CHAR, letter);
                    break;
            }
        }

        // True while the mouse has a new place that the forms have not heard of.
        public bool Waits => moved != null;

        // A mouse tells of a hundred places and more in a frame. The forms hear of the last one, and of none while
        // they are busy with what came before: messages go before paints and timers, so places that wait in a row
        // would hold up the whole page until the last one is done.
        public void MouseRests()
        {
            if (Volatile.Read(ref count) == 0)
                Move();
        }

        void Move()
        {
            if (moved is { } at)
                Mouse(Msg.WM_MOUSEMOVE, (IntPtr) buttons, at);
            moved = null;
        }

        void Mouse(Msg message, IntPtr wParam, Point at) => Next(() =>
            XplatUI.driver.SendMessage(IntPtr.Zero, message, wParam, (IntPtr) (at.Y << 16 | at.X)));

        void Button(in Sdl.Event e, Point at)
        {
            // the order of the three in SDL is left, middle, right
            var (mask, down, up, twice) = e.Button switch
            {
                1 => (1, Msg.WM_LBUTTONDOWN, Msg.WM_LBUTTONUP, Msg.WM_LBUTTONDBLCLK),
                2 => (0x10, Msg.WM_MBUTTONDOWN, Msg.WM_MBUTTONUP, Msg.WM_MBUTTONDBLCLK),
                3 => (2, Msg.WM_RBUTTONDOWN, Msg.WM_RBUTTONUP, Msg.WM_RBUTTONDBLCLK),
                _ => default
            };
            if (mask == 0)
                return;
            moved = at;
            Move();
            var pressed = e.Type == Sdl.MouseDown;
            buttons = pressed ? buttons | mask : buttons & ~mask;
            Mouse(!pressed ? up : e.Clicks == 2 ? twice : down, (IntPtr) buttons, at);
        }

        // To the control that has the focus. While a dialog is open, never to the page behind it.
        void Keyboard(Msg message, int value) => Next(() =>
        {
            var focus = Hwnd.ObjectFromHandle(XplatUI.driver.GetFocus());
            var to = focus is { Enabled: true } ? focus.Handle : XplatUI.driver.GetActive();
            if (to != IntPtr.Zero)
                XplatUI.driver.PostMessage(to, message, (IntPtr) value, IntPtr.Zero);
        });

        void Key(in Sdl.Event e)
        {
            var key = Name(e);
            if (key == Keys.None)
                return;
            var alt = (e.Modifiers & Sdl.ModAlt) != 0 && (e.Modifiers & Sdl.ModControl) == 0;
            var system = alt || key == Keys.Menu || key == Keys.F10;
            Keyboard(e.Type == Sdl.KeyDown ? system ? Msg.WM_SYSKEYDOWN : Msg.WM_KEYDOWN
                : system ? Msg.WM_SYSKEYUP : Msg.WM_KEYUP, (int) key);
        }

        // Letters go by what is printed on them, and the rest by its place, as on Windows. So do letters that are
        // not Latin, or a Russian keyboard would have no Ctrl+C.
        static Keys Name(in Sdl.Event e)
        {
            if (e.Key >= 'a' && e.Key <= 'z')
                return Keys.A + (e.Key - 'a');
            var code = e.ScanCode;
            if (code >= 4 && code <= 29 && e.Key > 0xff)
                return Keys.A + (code - 4);
            if (code >= 30 && code <= 38)
                return Keys.D1 + (code - 30);
            if (code >= 58 && code <= 69)
                return Keys.F1 + (code - 58);
            if (code >= 89 && code <= 99)
                return (e.Modifiers & Sdl.ModNum) != 0 ? pad[code - 89] : padMoves[code - 89];
            return code switch
            {
                39 => Keys.D0, 40 or 88 => Keys.Return, 41 => Keys.Escape, 42 => Keys.Back, 43 => Keys.Tab, 44 => Keys.Space,
                45 => Keys.OemMinus, 46 => Keys.Oemplus, 47 => Keys.OemOpenBrackets, 48 => Keys.OemCloseBrackets,
                49 or 50 => Keys.OemPipe, 51 => Keys.OemSemicolon, 52 => Keys.OemQuotes, 53 => Keys.Oemtilde,
                54 => Keys.Oemcomma, 55 => Keys.OemPeriod, 56 => Keys.OemQuestion, 57 => Keys.CapsLock,
                70 => Keys.PrintScreen, 71 => Keys.Scroll, 72 => Keys.Pause, 73 => Keys.Insert, 74 => Keys.Home,
                75 => Keys.PageUp, 76 => Keys.Delete, 77 => Keys.End, 78 => Keys.PageDown, 79 => Keys.Right,
                80 => Keys.Left, 81 => Keys.Down, 82 => Keys.Up, 83 => Keys.NumLock, 84 => Keys.Divide,
                85 => Keys.Multiply, 86 => Keys.Subtract, 87 => Keys.Add, 100 => Keys.OemBackslash, 101 => Keys.Apps,
                224 or 228 => Keys.ControlKey, 225 or 229 => Keys.ShiftKey, 226 => Keys.Menu,
                _ => Keys.None
            };
        }

        static readonly Keys[] pad =
        {
            Keys.NumPad1, Keys.NumPad2, Keys.NumPad3, Keys.NumPad4, Keys.NumPad5, Keys.NumPad6, Keys.NumPad7,
            Keys.NumPad8, Keys.NumPad9, Keys.NumPad0, Keys.Decimal
        };

        static readonly Keys[] padMoves =
        {
            Keys.End, Keys.Down, Keys.PageDown, Keys.Left, Keys.Clear, Keys.Right, Keys.Home, Keys.Up, Keys.PageUp,
            Keys.Insert, Keys.Delete
        };
    }
}
