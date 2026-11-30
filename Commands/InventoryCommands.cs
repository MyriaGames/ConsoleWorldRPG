namespace Myria.ConsoleApp.Commands
{
    public static class InventoryCommands
    {
        public static bool Handle(string input, Character Character)
        {
            if (input.StartsWith("equip "))
            {
                EquipItem(input.Substring(6).Trim(), Character);
                return true;
            }
            else if (input.StartsWith("unequip "))
            {
                Unequip(Character, input.Substring(8).Trim().ToLower());
                return true;
            }
            else if (input.StartsWith("use "))
            {
                UseItem(input.Substring(4).Trim(), Character);
                return true;
            }
            else if (input.StartsWith("inventory"))
            {
                Character.Inventory.ListItems();
                Console.WriteLine(Localization.T("console.inventory.money", Character.Money));
                return true;
            }
            else if (input.StartsWith("search "))
            {
                SearchInventory(Character, input.Substring(7).Trim());
                return true;
            }
            else if (input.StartsWith("show "))
            {
                ShowItem(Character, input.Substring(5).Trim());
                return true;
            }

            return false;
        }

        /// <summary>equip &lt;item&gt; [to &lt;slot&gt;] - the slot picks e.g. one of the six ring slots
        /// or a tool slot; without it the item goes into its first free slot.</summary>
        private static void EquipItem(string itemName, Character Character)
        {
            string? slotKey = null;
            int to = itemName.LastIndexOf(" to ", StringComparison.OrdinalIgnoreCase);
            if (to > 0)
            {
                string slotName = itemName[(to + 4)..].Trim().ToLowerInvariant();
                slotKey = SlotKeyFor(slotName);
                if (slotKey is null) { Printer.PrintError(Localization.T("console.inventory.unknown_slot", slotName)); return; }
                itemName = itemName[..to].Trim();
            }

            var match = ItemPicker.Resolve(itemName, Character);
            if (match is not EquipmentItem equipment)
            {
                Console.WriteLine(Localization.T("console.inventory.cannot_equip"));
                return;
            }
            if (!equipment.FitsClass(Character))
            {
                Console.WriteLine(Localization.T("console.inventory.class_cannot_equip"));
                return;
            }
            if (!equipment.MeetsLevel(Character))
            {
                Console.WriteLine(Localization.T("console.inventory.level_cannot_equip", equipment.RequiredLevel));
                return;
            }

            if (slotKey is not null && Character.EquipSlotFor(equipment, slotKey) is null)
            {
                Printer.PrintError(Localization.T("console.inventory.wrong_slot"));
                return;
            }

            if (ConsoleHubClient.IsConnected)
            {
                // The realm sends CharacterUpdated (bag + equipment) before it answers - no local mirror.
                var result = ConsoleHubClient.EquipItemAsync(equipment, slotKey).GetAwaiter().GetResult();
                if (result == null || !result.Success)
                {
                    Printer.PrintError(EquipFailure(result?.Reason));
                    return;
                }
            }
            // Lib's swap puts the previous piece (and an off-hand a two-hander pushes out) back in the bag.
            else if (!Character.Inventory.SwapEquipment(equipment, Character, slotKey, out var reason))
            {
                Printer.PrintError(EquipFailure(reason));
                return;
            }

            Printer.PrintSuccess(Localization.T("console.inventory.equipped", Localization.T(equipment.Name)));
        }

        /// <summary>Why an equip was refused, for the player: Lib/realm reason codes are localized,
        /// older plain-text reasons are shown as they are.</summary>
        private static string EquipFailure(string? reason) => reason switch
        {
            null             => Localization.T("console.inventory.equip_failed"),
            "inventory_full" => Localization.T("console.inventory.equip_inventory_full"),
            _                => reason
        };

        /// <summary>The slot key a typed slot name means (v0.3 revamp: weapon, offhand, helmet, chest,
        /// gloves, pants, boots, ring1-ring6, amulet, pickaxe/axe/sickle), or null.</summary>
        public static string? SlotKeyFor(string slot) => slot.Replace(" ", "") switch
        {
            "weapon" or "mainhand" or "primary"    => EquipmentType.Weapon,
            "offhand" or "secondary" or "shield"   => EquipmentType.OffHand,
            "helmet" or "helm" or "head"           => EquipmentType.Helmet,
            "chest" or "armor" or "body"           => EquipmentType.Armor,
            "gloves" or "hands"                    => EquipmentType.Gloves,
            "pants" or "legs"                      => EquipmentType.Pants,
            "boots" or "feet"                      => EquipmentType.Boots,
            "amulet" or "accessory" or "neck"      => EquipmentType.Accessory,
            "ring"                                 => EquipmentType.RingSlot(1),
            var r when r.StartsWith("ring") && int.TryParse(r[4..], out int i) && i >= 1 && i <= EquipmentType.RingSlots => EquipmentType.RingSlot(i),
            "pickaxe" or "ore"                     => EquipmentType.ToolSlot(GatheringType.Ore),
            "axe" or "tree"                        => EquipmentType.ToolSlot(GatheringType.Tree),
            "sickle" or "herb"                     => EquipmentType.ToolSlot(GatheringType.Herb),
            _                                      => null,
        };

        private static void Unequip(Character Character, string slot)
        {
            string? key = SlotKeyFor(slot);
            EquipmentItem? item = key is null ? null : Character.InSlot(key);

            if (item == null || key == null) { Printer.PrintError(Localization.T("console.inventory.no_item_in_slot", slot)); return; }

            if (ConsoleHubClient.IsConnected)
            {
                // CharacterUpdated (bag + equipment) arrives before the answer - no local mirror.
                bool ok = ConsoleHubClient.UnequipItemAsync(key).GetAwaiter().GetResult();
                if (!ok) { Printer.PrintError(Localization.T("console.inventory.unequip_failed")); return; }
                Printer.PrintSuccess(Localization.T("console.inventory.unequipped", Localization.T(item.Name)));
                return;
            }

            if (Character.Inventory.UnequipSlot(key, Character))
                Printer.PrintSuccess(Localization.T("console.inventory.unequipped", Localization.T(item.Name)));
            else
                Printer.PrintError(Localization.T("console.inventory.unequip_inventory_full"));
        }

        private static void UseItem(string itemName, Character Character)
        {
            var item = ItemPicker.Resolve(itemName, Character);
            if (item == null) { Console.WriteLine(Localization.T("console.inventory.dont_have", itemName)); return; }

            if (item is ConsumableItem consumable)
            {
                // v0.3 potion tiers: refused below the item's level (the realm and Lib refuse it too).
                if (!consumable.MeetsLevel(Character))
                {
                    Printer.PrintError(Localization.T("console.inventory.level_cannot_use", consumable.RequiredLevel));
                    return;
                }
                if (ConsoleHubClient.IsConnected)
                {
                    // The realm uses it on its character and pushes bag + vitals before answering.
                    bool ok = ConsoleHubClient.UseItemAsync(item.Id).GetAwaiter().GetResult();
                    if (!ok) { Printer.PrintError(Localization.T("console.inventory.use_failed")); return; }
                    Printer.PrintSuccess(Localization.T("console.inventory.used", Localization.T(item.Name)));
                    return;
                }

                consumable.Use(Character);
                Character.Inventory.ConsumeOne(item);
            }
            else
            {
                Console.WriteLine(Localization.T("console.inventory.cannot_use", Localization.T(item.Name)));
            }
        }

        private static void ShowItem(Character Character, string itemName)
        {
            // A bag item, or a worn one by its slot ('show weapon', 'show ring2').
            var item = ItemPicker.Resolve(itemName, Character)
                ?? (SlotKeyFor(itemName.ToLowerInvariant()) is { } slotKey ? Character.InSlot(slotKey) : null);

            if (item == null) { Printer.PrintError(Localization.T("console.inventory.no_item_named", itemName)); return; }

            Console.WriteLine(Localization.T("console.inventory.item_name", Localization.T(item.Name)
                + (item is EquipmentItem { UpgradeLevel: > 0 } up ? $" +{up.UpgradeLevel}" : "")));
            Console.WriteLine(Localization.T("console.inventory.item_description", Localization.T(item.Description)));

            if (item is EquipmentItem eq)
            {
                Console.WriteLine(Localization.T("console.inventory.bonuses_header"));
                PrintBonus("ATK",     eq.BonusATK);
                PrintBonus("DEF",     eq.BonusDEF);
                PrintBonus("MATK",    eq.BonusMATK);
                PrintBonus("MDEF",    eq.BonusMDEF);
                PrintBonus("Aim",     eq.BonusAim);
                PrintBonus("Evasion", eq.BonusEvasion);
                PrintBonus("STR",     eq.BonusSTR);
                PrintBonus("DEX",     eq.BonusDEX);
                PrintBonus("END",     eq.BonusEND);
                PrintBonus("INT",     eq.BonusINT);
                PrintBonus("SPR",     eq.BonusSPR);
                PrintBonus("Crit",    eq.BonusCrit);
                PrintBonus("Block",   eq.BonusBlock);
                PrintBonus("HP",      eq.BonusHP);
                PrintBonus("MP",      eq.BonusMP);
                if (eq.TwoHanded)
                    Console.WriteLine(Localization.T("console.inventory.two_handed"));

                if (eq.AllowedClasses.Any())
                    Console.WriteLine(Localization.T("console.inventory.usable_by", string.Join(", ", eq.AllowedClasses)));
                if (eq.RequiredLevel > 0)
                    Console.WriteLine(Localization.T("console.inventory.required_level", eq.RequiredLevel));
                PrintSet(eq, Character);
            }
            else if (item is ConsumableItem { RequiredLevel: > 1 } usable)
                Console.WriteLine(Localization.T("console.inventory.required_level", usable.RequiredLevel));
        }

        /// <summary>A set piece's set: pieces worn and each tier's bonuses for this character's skills
        /// (reached tiers green). Like Wpf's item tooltip, plus the effect bonuses most sets give.</summary>
        private static void PrintSet(EquipmentItem item, Character character)
        {
            if (Myria.Lib.Core.Services.Regestries.ItemSetRegistry.SetOf(item.Id) is not { } set) return;
            int worn = Myria.Lib.Core.Services.Regestries.ItemSetRegistry.EquippedPieces(character, set);
            Console.ForegroundColor = ConsoleColor.Cyan;
            Console.WriteLine(Localization.T("console.inventory.set_header", Localization.T(set.Name), worn, set.Items.Count));
            Console.ResetColor();
            foreach (var tier in set.Tiers.OrderBy(t => t.Pieces))
            {
                // A set covers every class: only the bonuses for skills this character has.
                foreach (var b in tier.Bonuses.Where(b => character.Skills.Any(s => s.Id == b.SkillId)))
                {
                    var parts = new List<string>();
                    if (b.Power != 0)          parts.Add(Localization.T("console.set.power", Math.Round(b.Power * 100)));
                    if (b.EffectPower != 0)    parts.Add(Localization.T("console.set.effect_power", Math.Round(b.EffectPower * 100)));
                    if (b.EffectDuration != 0) parts.Add(Localization.T("console.set.effect_duration", b.EffectDuration));
                    if (b.BuffMinutes != 0)    parts.Add(Localization.T("console.set.buff_minutes", b.BuffMinutes));
                    if (b.ManaCost != 0)       parts.Add(Localization.T("console.set.mana", Math.Round(-b.ManaCost * 100)));
                    if (b.Cooldown != 0)       parts.Add(Localization.T("console.set.cooldown", -b.Cooldown));
                    if (b.Aggro != 0)          parts.Add(Localization.T("console.set.aggro", (b.Aggro > 0 ? "+" : "") + Math.Round(b.Aggro * 100)));
                    string skill = SkillFactory.GetSkill(b.SkillId)?.Name ?? b.SkillId;
                    Console.ForegroundColor = worn >= tier.Pieces ? ConsoleColor.Green : ConsoleColor.DarkGray;
                    Console.WriteLine(Localization.T("console.inventory.set_tier", tier.Pieces, skill, string.Join(", ", parts)));
                    Console.ResetColor();
                }
            }
        }

        private static void SearchInventory(Character Character, string term)
        {
            var items = Character.Inventory.Items;
            IEnumerable<Item> result = term.ToLower() switch
            {
                "usable"    => items.Where(i => i is ConsumableItem),
                "equip"     => items.Where(i => i is EquipmentItem),
                "material"  => items.Where(i => i is MaterialItem),
                "weapon"    => items.OfType<EquipmentItem>().Where(e => e.SlotType == EquipmentType.Weapon || e.SlotType == EquipmentType.OffHand),
                "armor"     => items.OfType<EquipmentItem>().Where(e => e.SlotType is EquipmentType.Helmet or EquipmentType.Armor or EquipmentType.Gloves or EquipmentType.Pants or EquipmentType.Boots),
                "accessory" => items.OfType<EquipmentItem>().Where(e => e.SlotType == EquipmentType.Accessory || e.SlotType == EquipmentType.Ring),
                "tool"      => items.OfType<EquipmentItem>().Where(e => e.SlotType == EquipmentType.Tool),
                _           => items.Where(i => i.Name.Contains(term, StringComparison.OrdinalIgnoreCase))
            };

            if (!result.Any()) { Console.WriteLine(Localization.T("console.inventory.search_no_matches")); return; }

            Console.WriteLine(Localization.T("console.inventory.search_header", term));
            foreach (var item in result)
                Console.WriteLine(Localization.T("console.common.list_item", Localization.T(item.Name)));
        }

        private static void PrintBonus(string name, int value)
        {
            if (value != 0) Console.WriteLine(Localization.T("console.inventory.bonus_line", value, name));
        }

        private static void PrintBonus(string name, float value)
        {
            if (value != 0) Console.WriteLine(Localization.T("console.inventory.bonus_pct_line", value, name));
        }

    }

}
