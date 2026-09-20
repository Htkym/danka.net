using Danka.NET.Presentation.Memorial;
using Danka.NET.Presentation.People;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Danka.NET.UI.WinUI;

public sealed class WorkspaceEditorTemplateSelector : DataTemplateSelector
{
    public DataTemplate? People { get; set; }
    public DataTemplate? Memorial { get; set; }
    protected override DataTemplate? SelectTemplateCore(object item) => item switch
    {
        PeopleEditor => People,
        MemorialEditor => Memorial,
        _ => base.SelectTemplateCore(item)
    };
    protected override DataTemplate? SelectTemplateCore(object item, DependencyObject container) => SelectTemplateCore(item);
}
