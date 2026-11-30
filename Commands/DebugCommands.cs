namespace Myria.ConsoleApp.Commands
{
    public static class DebugCommands
    {
        private static bool _debug = false;

        public static bool Handle(string input, Character Character)
        {
            if (input == "/debug") { _debug = !_debug; return true; }
            if (!_debug) return false;

            if (input == "/help")
            {
                Printer.ShowDebugHelp();
                return true;
            }
            else if (input.StartsWith("/set ") && input.Length > 10 && input.Substring(5, 5) == "level")
            {
                if (int.TryParse(input.Substring(10), out int newLevel))
                {
                    while (Character.Level < newLevel)
                        Character.LevelUp();
                    SkillFactory.UpdateSkills(Character);
                    if (Character.Level > newLevel)
                        Console.WriteLine(Localization.T("console.debug.level_only_increase"));
                    return true;
                }
            }
            else if (input.StartsWith("/give "))
            {
                // /give <itemId> [count] - offline only (online the realm owns the bag).
                if (ConsoleHubClient.IsConnected) { Console.WriteLine(Localization.T("console.common.offline_only")); return true; }
                var parts = input[6..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                int count = parts.Length > 1 && int.TryParse(parts[1], out int n) && n > 0 ? n : 1;
                if (parts.Length == 0 || ItemFactory.CreateItem(parts[0], count) is not { } item)
                    Printer.PrintError(Localization.T("console.gather.item_not_found", parts.FirstOrDefault() ?? ""));
                else if (Character.Inventory.AddItem(item, Character))
                    Printer.PrintSuccess(Localization.T("console.npc.added_to_inventory", Localization.T(item.Name)));
                else
                    Printer.PrintError(Localization.T("console.npc.inventory_full"));
                return true;
            }
            else if (input == "/skillmaster")
            {
                SkillMasterHandler.SkillMasterMenu(Character);
                return true;
            }

            return false;
        }

    }

}
