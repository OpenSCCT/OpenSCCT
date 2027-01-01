using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using OpenScct.Core.Engine;
using OpenScct.Game.Devices;
using OpenScct.Game.Equipment;
using OpenScct.Game.SBase;
using OpenScctGame.Render.Characters;

namespace OpenScctGame.UI;

/// <summary>The Loadout page: slots, a catalogue and item details. Changes stay a draft until saved.</summary>
public partial class GearMenu : MenuPage
{
    private enum Category { Primary, Gadget }
    private GearMenuModel? _model;
    private bool _waitingForTeam;
    public Func<GearMenuModel?>? TeamModelSource { get; init; }
    private Category _category;
    private int _slot;
    private static readonly Dictionary<string, Inventory?> Items = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Texture2D?> _icons = new(StringComparer.OrdinalIgnoreCase);

    public GearMenu(GearMenuModel? model)
    {
        Name = "GearMenu";
        _model = model;
        _category = model?.Spy == false ? Category.Primary : Category.Gadget;
    }

    public event Action<GearMenuModel>? Applied;
    public event Action? Closed;
    public event Action? TeamSwapRequested;
    public bool CanSwitchTeam { get; init; }
    public bool OwnKeys { get; init; }

    public override void _Ready()
    {
        BuildLight();
    }

    public override void _Input(InputEvent e)
    {
        LightInput(e);
    }

    public override void _Process(double delta)
    {
        base._Process(delta);
        ProcessLight();
    }

    private string CurrentSelection() => _model is not { } m ? "" :
        _category == Category.Primary ? m.ChosenWeapon : m.Gadgets[_slot];

    /// <summary>The damage of a hit to the head and to the body at a distance.</summary>
    private static string DamageAt(SWeaponDefense weapon, int metres)
    {
        int body = WeaponRules.DistanceDamage(weapon, metres * 100f);
        int head = body * 3;
        if (weapon is SWeaponDefense_Shotgun shotgun)
        {
            body = (int)(body * 9 * shotgun.TotalShotgunDamageMultipler);
            head = (int)(head * 9 * shotgun.TotalShotgunDamageMultipler);
        }

        return metres * 100f > weapon.ShootingRange ? "Out of range" : $"{head} / {body}";
    }

    private static string UsesOf(SGadget gadget, string path) => path == OpenScct.Game.Svm.CloneGadget.ClassPath ? "Recharges every 60 s"
        : path == OpenScct.Game.Svm.MineHackGadget.ClassPath ? "2 per life" : gadget.Charge > 0 ? gadget.Charge.ToString() : "Reusable";

    private string Restriction(string path) => _model!.Restriction(path);

    private Texture2D? Icon(string path)
    {
        if (_icons.TryGetValue(path, out var known)) return known;
        string? file = null;
        if (StockAsset(path) is { } stock)
            file = Path.Combine(SkeletalModel.DefaultSharedRoot(), "chars", "SWeaponFirst", "textures", stock + "_icon.png");
        Texture2D? icon = null;
        if (file is not null && File.Exists(file)) icon = ImageTexture.CreateFromImage(Image.LoadFromFile(file));
        else if (Item(path) is { } item)
        {
            var atlas = UiStyle.Assets?.Texture("SHudTextures", item is SWeapon ? "Icones_Weapons" : "Icones_Gadgets");
            if (atlas is not null) icon = new AtlasTexture { Atlas = atlas, Region = new Rect2(item.IconU, item.IconV, 64, 64) };
        }
        _icons[path] = icon;
        return icon;
    }

    private static string? StockAsset(string path) => path switch
    {
        "SBase.SWeaponDefense" => "M160",
        "SBase.SWeaponDefense_Uzi" => "Hk81",
        "SBase.SWeaponDefense_Shotgun" => "BM401",
        _ => null,
    };

    private static string? StockDescription(string path) => path switch
    {
        "SBase.SWeaponDefense" => "The FN2000 is the standard Merc assault rifle. Switch between automatic and three-round burst fire, or use its telescopic scope for precise single shots.",
        "SBase.SWeaponDefense_Uzi" => "A compact submachine gun with a large magazine and fast automatic fire. Strong at close range, with faster damage loss over distance and no scope.",
        "SBase.SWeaponDefense_Shotgun" => "A pump-action shotgun firing nine pellets in a circular spread. Devastating nearby when the pellets connect; spread and damage loss limit its reach.",
        _ => null,
    };

    private static SWeaponDefense? WeaponInfo(string path) => Item(path) as SWeaponDefense;

    private static Inventory? Item(string path)
    {
        if (!Items.TryGetValue(path, out var item))
        {
            item = DeviceClasses.Index.Find(path)?.Create() as Inventory;
            Items[path] = item;
        }
        return item;
    }
}
