using System.Windows.Forms;

namespace MissionPlannerLinux
{
    // Text, to and from other programs. SDL has the clipboard of the desktop, on the window's thread.
    sealed class DesktopClipboard
    {
        readonly Window window;

        public DesktopClipboard(Window window) => this.window = window;

        string Text => window.Ask(Sdl.ClipboardText) ?? "";

        public void Serve()
        {
            // the primary selection is what a program of X11 marks, and is not copied
            XplatUI.ClipboardSetContent = (primary, data, copy) =>
            {
                var text = data as string ?? (data as IDataObject)?.GetData(DataFormats.UnicodeText) as string;
                if (!primary && text != null)
                    window.Ask(() => Sdl.SDL_SetClipboardText(text));
            };
            XplatUI.ClipboardGetContent = primary =>
                Text is { Length: > 0 } text ? new DataObject(DataFormats.UnicodeText, text) : new DataObject();
            XplatUI.ClipboardGetFormats = primary =>
                Text.Length > 0 ? new[] { DataFormats.UnicodeText, DataFormats.Text } : new string[0];
            XplatUI.ClipboardClear = primary =>
            {
                if (!primary)
                    window.Ask(() => Sdl.SDL_SetClipboardText(""));
            };
        }
    }
}
