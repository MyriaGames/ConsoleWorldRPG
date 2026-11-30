using Myria.ConsoleApp.Utils;
using Myria.Lib.Core.Entities;
using Myria.Lib.Core.Entities.Characters;
using Myria.Lib.Core.Entities.Items;
using Xunit;

namespace Myria.Console.Tests;

/// <summary>
/// ItemPicker is how every bag command (equip, use, sell, trade, shop deposit) finds the item the
/// player meant. Equipment doesn't stack, so a bag can hold several pieces with the same id that
/// differ only in upgrade level - picking by id alone handed the server the wrong piece.
/// </summary>
public class ItemPickerTests
{
    private static Character WithBag(params Item[] items)
    {
        var c = new Character("Picker", new Stats());
        c.Inventory.Items.Clear();
        c.Inventory.Items.AddRange(items);
        return c;
    }

    private static EquipmentItem Sword(int level) => new() { Id = "iron_sword", Name = "item.iron_sword", UpgradeLevel = level };
    private static MaterialItem Ore() => new() { Id = "copper_ore", Name = "item.copper_ore", StackSize = 5 };

    [Fact]
    public void ABagNumber_PicksThatEntry()
    {
        var plain = Sword(0); var upgraded = Sword(4);
        var c = WithBag(Ore(), plain, upgraded);
        Assert.Same(upgraded, ItemPicker.Resolve("3", c));
    }

    [Fact]
    public void ABagNumberOutsideTheBag_PicksNothing()
    {
        var c = WithBag(Ore());
        Assert.Null(ItemPicker.Resolve("0", c));
        Assert.Null(ItemPicker.Resolve("2", c));
    }

    [Fact]
    public void IdPlusLevel_PicksThePieceWithThatUpgrade()
    {
        var plain = Sword(0); var upgraded = Sword(4);
        var c = WithBag(plain, upgraded);
        Assert.Same(upgraded, ItemPicker.Resolve("iron_sword+4", c));
        Assert.Same(plain, ItemPicker.Resolve("iron+0", c));
    }

    [Fact]
    public void IdPlusALevelNobodyHas_PicksNothing()
    {
        var c = WithBag(Sword(0), Sword(4));
        Assert.Null(ItemPicker.Resolve("iron_sword+7", c));
    }

    [Fact]
    public void APlainIdPrefix_StillWorksLikeBefore()
    {
        var ore = Ore();
        var c = WithBag(Sword(2), ore);
        Assert.Same(ore, ItemPicker.Resolve("copper", c));
    }

    [Fact]
    public void EmptyInput_PicksNothing()
    {
        Assert.Null(ItemPicker.Resolve("  ", WithBag(Ore())));
    }
}
