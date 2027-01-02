namespace Danka.NET.UI.WinUI;

internal static partial class DankaUI
{
    public static Element SettingToggle(string id, string label, bool value, Action<bool> update) =>
        ToggleSwitch(value, update, "オン", "オフ", label).AutomationId(id).AutomationName(label).WithKey(id);

    public static Element PresetField(string id, string name, string customId, string customName,
        SettingPreset[] options, string value, bool custom, Action<bool> setCustom, Action<string> update)
    {
        var selected = custom ? SettingPreset.Custom : SettingPreset.For(options, value);
        return VStack(8,
            Choice(id, name, options, selected, option => option.Label, option =>
            {
                setCustom(option == SettingPreset.Custom);
                update(option == SettingPreset.Custom ? value : option.Value.ToString());
            }),
            selected == SettingPreset.Custom ? Field(customId, customName, value, text =>
            {
                setCustom(true);
                update(text);
            }, japanese: false) : null);
    }
}
