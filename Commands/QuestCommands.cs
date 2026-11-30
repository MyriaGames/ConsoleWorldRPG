using Myria.Lib.Core.Services.Formatter;
using Myria.Lib.Core.Systems.World;
using Myria.ConsoleApp.Entities.NPCs;

namespace Myria.ConsoleApp.Commands
{
    /// <summary>
    /// The quest log (Wpf: Page_QuestList). The Console had no way to see accepted quests, their
    /// progress or rewards - only the NPC dialogs.
    /// <list type="bullet">
    /// <item><c>quests</c> - active quests, numbered, with progress</item>
    /// <item><c>quest &lt;n&gt;</c> - one quest: description, objectives, rewards, where to hand it in</item>
    /// <item><c>quest abandon &lt;n&gt;</c> - drops an active quest (online through the realm)</item>
    /// <item><c>quests available</c> - quests you could take now, with their NPC</item>
    /// <item><c>quest take &lt;n&gt;</c> / <c>quest return &lt;n&gt;</c> - a repeatable quest handed in at
    /// its NPC once can be taken and returned from here (Wpf's list; the realm's QuestAction rule)</item>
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
            if (input is "quests available" or "quest available")
            {
                ShowAvailable(character);
                return true;
            }
            if (input.StartsWith("quest abandon "))
            {
                Abandon(character, input[14..].Trim());
                return true;
            }
            if (input.StartsWith("quest take "))
            {
                Take(character, input[11..].Trim());
                return true;
            }
            if (input.StartsWith("quest return "))
            {
                Return(character, input[13..].Trim());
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

        /// <summary>Quests the character could take now (not held already, no generated ones - those
        /// come from an NPC's live stock), in the order 'quest take' numbers them.</summary>
        private static List<Quest> Available(Character character)
        {
            int partySize = Math.Max(1, ConsoleHubClient.CurrentPartyMembers.Count);
            return QuestManager.GetAvailableForCharacter(character, partySize)
                .Where(q => !q.IsDynamic && !character.ActiveQuests.Any(a => a.Id == q.Id))
                .ToList();
        }

        /// <summary>The realm's rule (GameHub.IsRemoteRepeat): a repeatable, non-generated quest handed
        /// in at its NPC at least once can be taken and returned from anywhere.</summary>
        private static bool IsRemoteRepeat(Character character, Quest quest) =>
            quest.IsRepeatable && !quest.IsDynamic
            && character.RepeatableQuestRecords.TryGetValue(quest.Id, out var rec) && rec.TimesCompleted >= 1;

        private static string NpcName(string? npcId) =>
            !string.IsNullOrEmpty(npcId) && NpcService.TryGet(npcId, out var npc) && npc != null ? npc.ToString() : "?";

        private static void ShowAvailable(Character character)
        {
            var available = Available(character);
            if (available.Count == 0)
            {
                Console.WriteLine(Localization.T("console.quests.available_none"));
                return;
            }
            Console.WriteLine(Localization.T("console.quests.available_header", available.Count));
            for (int i = 0; i < available.Count; i++)
            {
                var q = available[i];
                bool remote = IsRemoteRepeat(character, q);
                Console.ForegroundColor = remote ? ConsoleColor.Green : ConsoleColor.Gray;
                Console.Write($"  {i + 1,2}. [Lv {q.RequiredLevel}] {QuestText.Name(q)}");
                Console.ResetColor();
                Console.WriteLine(remote
                    ? "  " + Localization.T("console.quests.take_here")
                    : "  " + Localization.T("console.quests.from_npc", NpcName(q.GiverNpcId)));
            }
            Console.WriteLine(Localization.T("console.quests.available_hint"));
        }

        private static void Take(Character character, string number)
        {
            var available = Available(character);
            if (!int.TryParse(number, out int n) || n < 1 || n > available.Count)
            {
                Printer.PrintError(Localization.T("console.quests.no_such_available", number));
                return;
            }
            var template = available[n - 1];
            if (!IsRemoteRepeat(character, template))
            {
                Printer.PrintError(Localization.T("console.quests.take_at_npc", NpcName(template.GiverNpcId)));
                return;
            }
            if (QuestDialogHandler.Accept(character, template) is not { } quest) return;
            Console.WriteLine(quest.IsTalkOnly
                ? Localization.T("console.quest.accepted_completed", QuestText.Name(quest))
                : Localization.T("console.quest.accepted", QuestText.Name(quest)));
        }

        private static void Return(Character character, string number)
        {
            // Online the server keeps the counters (combat runs there) - fetch them first.
            if (ConsoleHubClient.IsConnected) ConsoleHubClient.SyncQuestProgress(character);
            else QuestManager.UpdateItemProgress(character);

            if (Pick(character, number) is not { } q) return;
            if (q.Status != QuestStatus.Completed)
            {
                Printer.PrintError(Localization.T("console.quests.not_done", QuestText.Name(q)));
                return;
            }
            if (!IsRemoteRepeat(character, q))
            {
                Printer.PrintError(Localization.T("console.quests.return_at_npc", NpcName(q.ReturnNpcIdResolved)));
                return;
            }
            if (QuestDialogHandler.HandIn(character, q))
                Console.WriteLine(Localization.T("console.quest.returned", QuestText.Name(q)));
        }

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
            if (Pick(character, number) is not { } q) return;
            if (ConsoleHubClient.IsConnected)
            {
                // The realm drops it first (and releases a dynamic quest's grant) - dropping it only
                // locally brought it back on the next login. Its questProgress push only updates the
                // counters of quests still held, so the local copy goes once the realm said yes (as Wpf).
                if (!ConsoleHubClient.AbandonQuestAsync(q.Id).GetAwaiter().GetResult())
                {
                    Printer.PrintError(Localization.T("console.quests.abandon_failed"));
                    return;
                }
                character.ActiveQuests.Remove(q);
                Printer.PrintSuccess(Localization.T("console.quests.abandoned", QuestText.Name(q)));
                return;
            }
            character.ActiveQuests.Remove(q);
            if (q.IsDynamic) QuestManager.UnregisterDynamic(q.Id);
            Printer.PrintSuccess(Localization.T("console.quests.abandoned", QuestText.Name(q)));
        }
    }
}
