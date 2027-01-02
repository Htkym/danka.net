using System.Runtime.InteropServices;

namespace Danka.NET.UI.WinUI;

internal static class JapaneseInput
{
    public static void SetOpen(bool open)
    {
        const int japanese = 0x0411;
        if (DankaUI.EditingComposition.IsComposing || (GetKeyboardLayout(0) & 0xffff) != japanese) return;
        var window = GetFocus();
        if (window == 0) return;
        var context = ImmGetContext(window);
        if (context == 0) return;
        try
        {
            if (ImmGetOpenStatus(context) != open) ImmSetOpenStatus(context, open);
        }
        finally { ImmReleaseContext(window, context); }
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint GetKeyboardLayout(uint thread);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint GetFocus();

    [DllImport("imm32.dll", ExactSpelling = true)]
    private static extern nint ImmGetContext(nint window);

    [DllImport("imm32.dll", ExactSpelling = true)]
    private static extern bool ImmReleaseContext(nint window, nint context);

    [DllImport("imm32.dll", ExactSpelling = true)]
    private static extern bool ImmGetOpenStatus(nint context);

    [DllImport("imm32.dll", ExactSpelling = true)]
    private static extern bool ImmSetOpenStatus(nint context, bool open);
}
