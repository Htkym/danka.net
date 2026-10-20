using System.Windows.Input;

namespace Danka.NET.UI.WinUI;

internal static class CommandInput
{
    public static void Execute(ICommand command)
    {
        if (command.CanExecute(null)) command.Execute(null);
    }
}
