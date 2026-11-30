namespace Myria.ConsoleApp.Utils
{
    /// <summary>
    /// Turns what the player typed into one bag item. Besides Lib's id-prefix match
    /// (<see cref="InventoryUtils.ResolveInventoryItem"/>) it understands
    /// <list type="bullet">
    /// <item>a bag number from the <c>inventory</c> list (<c>equip 3</c>), and</item>
    /// <item>an id with an upgrade level (<c>iron_sword+4</c>),</item>
    /// </list>
    /// since equipment doesn't stack and several pieces can share an id - the id alone picked the
    /// first one, so the wrong piece got equipped, sold or traded.
    /// </summary>
    public static class ItemPicker
    {
        public static Item? Resolve(string input, Character character)
        {
            input = input.Trim();
            if (input.Length == 0) return null;
            var items = character.Inventory.Items;

            if (int.TryParse(input, out int number))
                return number >= 1 && number <= items.Count ? items[number - 1] : null;

            int plus = input.LastIndexOf('+');
            if (plus > 0 && int.TryParse(input[(plus + 1)..], out int level))
            {
                string id = input[..plus].Trim();
                var pieces = items.OfType<EquipmentItem>()
                    .Where(e => e.UpgradeLevel == level && e.Id.StartsWith(id, StringComparison.OrdinalIgnoreCase))
                    .ToList();
                return pieces.Select(p => p.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() == 1 ? pieces[0] : null;
            }

            return InventoryUtils.ResolveInventoryItem(input, character);
        }
    }
}
