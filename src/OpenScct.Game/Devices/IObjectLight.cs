namespace OpenScct.Game.Devices;

/// <summary>
/// A light a gameplay object can switch through its ObjectLights (STriggerLight.LightOn and LightOff).
/// </summary>
public interface IObjectLight
{
    /// <summary>STriggerLight.LightOn.</summary>
    void LightOn();

    /// <summary>STriggerLight.LightOff. <paramref name="bMalfunction"/> is set for a chaff or sticky lock.</summary>
    void LightOff(bool bMalfunction = false);
}
