using System;
using System.Runtime.InteropServices;

namespace MissionPlannerLinux
{
    // The calls into SDL2 that the program makes, and the names of its header files that they take.
    static class Sdl
    {
        const string Library = "libSDL2-2.0.so.0";

        public const uint InitVideo = 0x20;
        public const uint WindowOpenGl = 0x2, WindowHidden = 0x8, WindowResizable = 0x20;
        public const int GlStencilSize = 7;

        public const uint Quit = 0x100, WindowEvent = 0x200, KeyDown = 0x300, KeyUp = 0x301, TextInput = 0x303,
            MouseMotion = 0x400, MouseDown = 0x401, MouseUp = 0x402, MouseWheel = 0x403;

        public const byte WindowExposed = 3, WindowSizeChanged = 6;

        // Alt is the left one. The right one is AltGr, which only chooses a letter.
        public const ushort ModControl = 0xC0, ModAlt = 0x100, ModNum = 0x1000;

        [StructLayout(LayoutKind.Explicit, Size = 64)]
        public unsafe struct Event
        {
            [FieldOffset(0)] public uint Type;
            [FieldOffset(12)] public byte Window;
            [FieldOffset(16)] public int ScanCode;
            [FieldOffset(20)] public int Key;
            [FieldOffset(24)] public ushort Modifiers;
            [FieldOffset(12)] public fixed byte Text[32];
            [FieldOffset(16)] public byte Button;
            [FieldOffset(18)] public byte Clicks;
            [FieldOffset(20)] public int X;
            [FieldOffset(24)] public int Y;
            [FieldOffset(32)] public float WheelY;
        }

        public struct Rect
        {
            public int X, Y, Width, Height;
        }

        [DllImport(Library)]
        public static extern int SDL_Init(uint subsystems);

        [DllImport(Library)]
        static extern IntPtr SDL_GetError();

        [DllImport(Library)]
        public static extern int SDL_SetHint([MarshalAs(UnmanagedType.LPUTF8Str)] string name,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string value);

        [DllImport(Library)]
        public static extern int SDL_GetDisplayUsableBounds(int display, out Rect bounds);

        [DllImport(Library)]
        public static extern IntPtr SDL_CreateWindow([MarshalAs(UnmanagedType.LPUTF8Str)] string title, int x, int y,
            int width, int height, uint flags);

        [DllImport(Library)]
        public static extern void SDL_SetWindowMinimumSize(IntPtr window, int width, int height);

        [DllImport(Library)]
        public static extern void SDL_MaximizeWindow(IntPtr window);

        [DllImport(Library)]
        public static extern void SDL_SetWindowTitle(IntPtr window, [MarshalAs(UnmanagedType.LPUTF8Str)] string title);

        [DllImport(Library)]
        public static extern void SDL_DestroyWindow(IntPtr window);

        [DllImport(Library)]
        public static extern int SDL_GL_SetAttribute(int attribute, int value);

        [DllImport(Library)]
        public static extern int SDL_GL_GetAttribute(int attribute, out int value);

        [DllImport(Library)]
        public static extern IntPtr SDL_GL_CreateContext(IntPtr window);

        [DllImport(Library)]
        public static extern IntPtr SDL_GL_GetProcAddress([MarshalAs(UnmanagedType.LPUTF8Str)] string name);

        [DllImport(Library)]
        public static extern int SDL_GL_SetSwapInterval(int refreshes);

        [DllImport(Library)]
        public static extern void SDL_GL_GetDrawableSize(IntPtr window, out int width, out int height);

        [DllImport(Library)]
        public static extern void SDL_GL_SwapWindow(IntPtr window);

        [DllImport(Library)]
        public static extern uint SDL_RegisterEvents(int count);

        [DllImport(Library)]
        public static extern int SDL_PushEvent(ref Event e);

        [DllImport(Library)]
        public static extern int SDL_PollEvent(out Event e);

        [DllImport(Library)]
        public static extern int SDL_WaitEventTimeout(out Event e, int milliseconds);

        [DllImport(Library)]
        public static extern void SDL_StartTextInput();

        [DllImport(Library)]
        public static extern IntPtr SDL_CreateSystemCursor(int shape);

        [DllImport(Library)]
        public static extern void SDL_SetCursor(IntPtr cursor);

        [DllImport(Library)]
        public static extern int SDL_SetClipboardText([MarshalAs(UnmanagedType.LPUTF8Str)] string text);

        [DllImport(Library)]
        static extern IntPtr SDL_GetClipboardText();

        [DllImport(Library)]
        static extern void SDL_free(IntPtr memory);

        public static string ClipboardText()
        {
            var text = SDL_GetClipboardText();
            try
            {
                return Marshal.PtrToStringUTF8(text);
            }
            finally
            {
                SDL_free(text);
            }
        }

        // Ends with SDL's own words if a call has failed.
        public static void Check(bool worked)
        {
            if (!worked)
                throw new InvalidOperationException("SDL: " + Marshal.PtrToStringUTF8(SDL_GetError()));
        }
    }
}
