using System;
using System.Runtime.InteropServices;

namespace MissionPlannerLinux
{
    // The calls into SDL2 that the program makes. SDL.h has their description.
    static class Sdl
    {
        const string Library = "libSDL2-2.0.so.0";

        public const uint InitVideo = 0x20;
        public const uint WindowOpenGl = 0x2, WindowHidden = 0x8;

        [DllImport(Library)]
        public static extern int SDL_Init(uint subsystems);

        [DllImport(Library)]
        static extern IntPtr SDL_GetError();

        [DllImport(Library)]
        public static extern IntPtr SDL_CreateWindow([MarshalAs(UnmanagedType.LPUTF8Str)] string title, int x, int y,
            int width, int height, uint flags);

        [DllImport(Library)]
        public static extern IntPtr SDL_GL_CreateContext(IntPtr window);

        [DllImport(Library)]
        public static extern IntPtr SDL_GL_GetProcAddress([MarshalAs(UnmanagedType.LPUTF8Str)] string name);

        // Ends with SDL's own words if a call that returns false here has failed.
        public static void Check(bool worked)
        {
            if (!worked)
                throw new InvalidOperationException("SDL: " + Marshal.PtrToStringUTF8(SDL_GetError()));
        }
    }
}
