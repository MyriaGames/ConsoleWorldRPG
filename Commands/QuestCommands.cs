using Myria.Lib.Core.Services.Formatter;
using Myria.Lib.Core.Systems.World;

namespace Myria.ConsoleApp.Commands
{
    /// <summary>
    /// The quest log (Wpf: Page_QuestList). The Console had no way to see accepted quests, their
    /// progress or rewards - only the NPC dialogs.
    /// <list type="bullet">
    /// <item><c>quests</c> - active quests, numbered, with progress</item>
    /// <item><c>quest &lt;n&gt;</c> - one quest: description, objectives, rewards, where to hand it in</item>
    /// <item><c>quest abandon &lt;n&gt;</c> - offline only: the realm has no way to drop a quest yet</item>
    /// </list>
    /// </summary>
    public static class QuestCommands
    {
        public static bool Handle(string input, Character character)
        {
            if (input is "quests" or "quest" or "questlog")
            {
                ShowLog(character);
                return true;
            }
            if (input.StartsWith("quest abandon "))
            {
                Abandon(character, input[14..].Trim());
                return true;
            }
            if (input.StartsWith("quest "))
            {
                ShowQuest(character, input[6..].Trim());
                return true;
            }
            return false;
        }

        private static List<Quest> Active(Character character) =>
            character.ActiveQuests.Where(q => q.Status != QuestStatus.Returned).ToList();

        private static void ShowLog(Character character)
        {
            var active = Active(character);
            if (active.Count == 0)
            {
                Console.WriteLine(Localization.T("console.quests.none"));
                return;
            }
            Console.WriteLine(Localization.T("console.quests.header", active.Count, character.CompletedQuests.Count));
            for (int i = 0; i < active.Count; i++)
            {
                var q = active[i];
                bool done = q.Status == QuestStatus.Completed;
                Console.ForegroundColor = done ? ConsoleColor.Green : ConsoleColor.Yellow;
                Console.Write($"  {i + 1,2}. ");
                Console.Write(QuestText.Name(q));
                Console.ResetColor();
                Console.WriteLine(done ? "  " + Localization.T("console.quests.ready") : "");
                foreach (var line in QuestFormatter.BuildProgressText(q).Split('\n'))
                    Console.WriteLine("        " + line);
            }
            Console.WriteLine(Localization.T("console.quests.hint"));
        }

        private static Quest? Pick(Character character, string number)
        {
            var active = Active(character);
            if (int.TryParse(number, out int n) && n >= 1 && n <= active.Count) return active[n - 1];
            Printer.PrintError(Localization.T("console.quests.no_such", number));
            return null;
        }

        private static void ShowQuest(Character character, string number)
        {
            if (Pick(character, number) is not { } q) return;
            Console.WriteLine();
            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.WriteLine($"== {QuestText.Name(q)} [Lv {q.RequiredLevel}] ==");
            Console.ResetColor();
            Console.WriteLine(QuestText.Description(q));
            Console.WriteLine();
            Console.WriteLine(Localization.T("console.quests.progress"));
            foreach (var line in QuestFormatter.BuildProgressText(q).Split('\n'))
                Console.WriteLine("  " + line);
            var rewards = QuestFormatter.BuildRewardsLine(q);
            if (rewards.Count > 0)
            {
                Console.WriteLine(Localization.T("console.quests.rewards"));
                foreach (var r in rewards) Console.WriteLine("  " + r);
            }
            if (!string.IsNullOrEmpty(q.ReturnNpcIdResolved) && NpcService.TryGet(q.ReturnNpcIdResolved, out var npc) && npc != null)
                Console.WriteLine(Localization.T("console.quests.return_to", npc.ToString()));
        }

        private static void Abandon(Character character, string number)
        {
            if (ConsoleHubClient.IsConnected)
            {
                // GameHub has no AbandonQuest: dropping it here only would bring it back on the next
                // login (Wpf has that bug - reported as CON-003).
                Printer.PrintError(Localization.T("console.quests.abandon_online"));
                return;
            }
            if (Pick(character, number) is not { } q) return;
            character.ActiveQuests.Remove(q);
            if (q.IsDynamic) QuestManager.UnregisterDynamic(q.Id);
            Printer.PrintSuccess(Localization.T("console.quests.abandoned", QuestText.Name(q)));
        }
    }
}
