using Danka.NET.Presentation.Memorial;
using Danka.NET.Presentation.People;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Danka.NET.UI.WinUI;

public sealed class WorkspaceEditorTemplateSelector : DataTemplateSelector
{
    public DataTemplate? People { get; set; }
    public DataTemplate? Memorial { get; set; }
    public DataTemplate? Deceased { get; set; }
    public DataTemplate? Burial { get; set; }
    public DataTemplate? Map { get; set; }
    public DataTemplate? Protection { get; set; }
    public DataTemplate? DirectorySettings { get; set; }
    public DataTemplate? Admin { get; set; }
    protected override DataTemplate? SelectTemplateCore(object item) => item switch
    {
        PeopleEditor => People,
        MemorialEditor => Memorial,
        Danka.NET.Presentation.Deceased.DeceasedEditor => Deceased,
        Danka.NET.Presentation.Burial.BurialEditor => Burial,
        Danka.NET.Presentation.Maps.MapEditor => Map,
        Danka.NET.Presentation.Protection.ProtectionEditor => Protection,
        Danka.NET.Presentation.Settings.DirectorySettingsEditor => DirectorySettings,
        Danka.NET.Presentation.Security.AdminEditor => Admin,
        _ => base.SelectTemplateCore(item)
    };
    protected override DataTemplate? SelectTemplateCore(object item, DependencyObject container) => SelectTemplateCore(item);
}
