using Godot;
using OpenScctGame.UI;

namespace OpenScctGame.Options;

public partial class OptionsMenu
{
    /// <summary>The unsaved choice; null while it is as saved. It is kept with the online settings, not in the settings file.</summary>
    private bool? _unlockOffline;

    private bool OfflineEquipmentChanged => _unlockOffline is { } on && on != OfflineEquipment.On;

    private void OfflineEquipmentRow(GridContainer grid)
    {
        Section(grid, "Equipment levels", OfflineEquipment.OptionHelp);
        Check(grid, OfflineEquipment.Label, "unlock_equipment_offline", _unlockOffline ?? OfflineEquipment.On, on => _unlockOffline = on);
        _controls["unlock_equipment_offline"].TooltipText = OfflineEquipment.OptionHelp;
    }

    private void SaveOfflineEquipment()
    {
        if (_unlockOffline is { } on) OfflineEquipment.On = on;
        _unlockOffline = null;
    }
}
