using Myria.Lib.Core.Services;
using Myria.Lib.Core.Systems.Enums;
using Myria.Lib.Core.Systems.World;

namespace Myria.ConsoleApp.Entities.NPCs
{
    // Mirrors Myria.Wpf's QuestDialogPanel/DialogPanel split — quest offer/return flow and the
    // shared dialog-line playback used by both.
    internal static class QuestDialogHandler
    {
        // ── CN3: Quest return flow ───────────────────────────────────────────────

        public static void OfferQuestReturns(Character Character, Npc npc)
        {
            // Online the server keeps the counters (combat runs there) - fetch them first.
            if (ConsoleHubClient.IsConnected) ConsoleHubClient.SyncQuestProgress(Character);

            // Only what this NPC takes back (its return NPC, and room for generated quests), as Wpf's
            // dialog. Every NPC used to offer every finished quest - from when quests had no NPC ids.
            var returnable = QuestManager.GetReturnableForNpc(Character, npc.Id);

            if (returnable.Count == 0) return;

            Console.WriteLine(Localization.T("console.quest.returns_header"));
            for (int i = 0; i < returnable.Count; i++)
                Console.WriteLine(Localization.T("console.quest.numbered_line", i + 1, QuestText.Name(returnable[i])));

            Console.Write(Localization.T("console.quest.return_prompt"));
            if (!int.TryParse(ConsoleInput.ReadLine(), out int choice) || choice < 1 || choice > returnable.Count)
                return;

            var quest = returnable[choice - 1];

            if (quest.IsDynamic)
            {
                if (!PlayDialog(quest, Character, npc, isReturn: true))
                {
                    Console.WriteLine(Localization.T("console.quest.return_cancelled"));
                    return;
                }
                if (DynamicQuestHandler.HandIn(Character, quest))
                    Console.WriteLine(Localization.T("console.quest.returned", QuestText.Name(quest)));
                return;
            }

            // CN8: play return dialog before completing
            if (!PlayDialog(quest, Character, npc, isReturn: true))
            {
                Console.WriteLine(Localization.T("console.quest.return_cancelled"));
                return;
            }

            if (HandIn(Character, quest))
                Console.WriteLine(Localization.T("console.quest.returned", QuestText.Name(quest)));
        }

        /// <summary>
        /// Hands in a finished (non-generated) quest - at its NPC, or from the quest log for a
        /// repeatable done before. Online the realm decides and pays; offline the rewards are paid
        /// here. Prints why it was refused and returns false then.
        /// </summary>
        internal static bool HandIn(Character Character, Quest quest)
        {
            // Rewards that don't fit would be lost (the server refuses such a hand-in too).
            if (!quest.CanReceiveRewards(Character))
            {
                Printer.PrintError(Localization.T("quest.reward.noSpace"));
                return false;
            }

            if (ConsoleHubClient.IsConnected)
            {
                // The server checks the objectives, takes the delivered items and pays out; bag, gold,
                // XP, jobs and quest counters come with the CharacterUpdated push before its answer.
                // Locally only the quest lists move (they used to get the rewards a second time, and
                // kept them even when the server refused).
                if (!ConsoleHubClient.QuestActionAsync(quest.Id, isReturn: true).GetAwaiter().GetResult())
                {
                    Printer.PrintError(Localization.T("console.quest.return_refused"));
                    return false;
                }
            }
            else
            {
                QuestManager.ConsumeRequiredItems(Character, quest);   // delivered items leave the bag
                quest.GrantRewards(Character);
            }

            if (quest.IsRepeatable)
            {
                if (!Character.RepeatableQuestRecords.TryGetValue(quest.Id, out var rec))
                {
                    rec = new RepeatRecord();
                    Character.RepeatableQuestRecords[quest.Id] = rec;
                }
                if (rec.LastCompletionDate?.Date != DateTime.Today)
                    rec.CompletionsToday = 0;
                rec.TimesCompleted++;
                rec.CompletionsToday++;
                rec.LastCompletionDate = DateTime.Now;
                Character.ActiveQuests.Remove(quest);
            }
            else
            {
                quest.Status = QuestStatus.Returned;
                Character.CompletedQuests.Add(quest);
                Character.ActiveQuests.Remove(quest);
            }
            return true;
        }

        // ── Quest acceptance ─────────────────────────────────────────────────────

        public static void OfferQuestAcceptance(Character Character, Npc npc)
        {
            // Only this NPC's quests (GiverNpcId), as Wpf's dialog - every NPC used to offer every
            // quest, spoken by the wrong NPC (and the realm refuses one whose giver isn't in the room).
            // CurrentPartyMembers is the full party list (includes self); 0 means solo.
            int partySize = Math.Max(1, ConsoleHubClient.CurrentPartyMembers.Count);
            var available = QuestManager.GetAcceptableForNpc(Character, npc.Id, partySize)
                .Where(q => !Character.ActiveQuests.Any(a => a.Id == q.Id))
                .ToList();

            if (available.Count == 0) return;

            Console.WriteLine(Localization.T("console.quest.available_header"));
            for (int i = 0; i < available.Count; i++)
                Console.WriteLine(Localization.T("console.quest.available_line", i + 1, available[i].RequiredLevel, Localization.T(available[i].Name), Localization.T(available[i].Description)));

            Console.Write(Localization.T("console.quest.accept_prompt"));
            if (!int.TryParse(ConsoleInput.ReadLine(), out int choice) || choice < 1 || choice > available.Count)
                return;

            var template = available[choice - 1];

            // CN8: play accept dialog; Character can still decline at the end
            if (!PlayDialog(template, Character, npc, isReturn: false))
            {
                Console.WriteLine(Localization.T("console.quest.declined"));
                return;
            }

            if (Accept(Character, template) is not { } quest) return;

            Console.WriteLine(quest.IsTalkOnly
                ? Localization.T("console.quest.accepted_completed", Localization.T(quest.Name))
                : Localization.T("console.quest.accepted", Localization.T(quest.Name)));
        }

        /// <summary>
        /// Takes a quest - from its NPC, or from the quest log for a repeatable done before. Online
        /// the realm decides first; prints why it was refused and returns null then.
        /// </summary>
        internal static Quest? Accept(Character Character, Quest template)
        {
            Quest quest;
            if (ConsoleHubClient.IsConnected)
            {
                // Server first: it checks the conditions and hands out the accept items (they come
                // with the CharacterUpdated push before its answer, so they aren't granted here).
                if (!ConsoleHubClient.QuestActionAsync(template.Id, isReturn: false).GetAwaiter().GetResult())
                {
                    Printer.PrintError(Localization.T("console.quest.accept_refused"));
                    return null;
                }
                quest = template.Clone();
                quest.Status = quest.IsTalkOnly ? QuestStatus.Completed : QuestStatus.InProgress;
                foreach (var key in quest.RequiredKills.Keys) quest.KillProgress[key] = 0;
                foreach (var key in quest.RequiredItems.Keys) quest.ItemProgress[key] = 0;
                Character.ActiveQuests.Add(quest);
                QuestManager.UpdateItemProgress(Character);   // items already carried count
            }
            else
            {
                // Also grants the accept items and counts items already carried.
                quest = QuestManager.StartQuest(Character, template);
            }
            return quest;
        }

        // ── CN8: Quest dialog ─────────────────────────────────────────────────────

        private static bool PlayDialog(Quest quest, Character Character, Npc npc, bool isReturn)
        {
            var lines = isReturn ? quest.ReturnDialog : quest.AcceptDialog;
            // Authored dialog lines are locale keys (e.g. "quest.co1_first_day.accept.1"); the
            // fallback below is literal display text, not a key, so it must not be translated.
            bool isFallback = lines == null || lines.Count == 0;
            if (isFallback) // generated quests have no authored dialog - their description is the line
                lines = new List<DialogLine> { new() { Speaker = "npc", Text = quest.IsDynamic ? QuestText.Description(quest) : "..." } };

            Console.WriteLine();
            string header = $" {QuestText.Name(quest)} [Lv {quest.RequiredLevel}] ";
            int padLen = Math.Max(0, 60 - header.Length);
            Console.WriteLine("─" + header + new string('─', padLen));

            for (int i = 0; i < lines.Count; i++)
            {
                string speaker = ResolveSpeakerConsole(lines[i].Speaker, Character, npc);
                string text    = isFallback ? lines[i].Text : Localization.T(lines[i].Text);
                Console.WriteLine(Localization.T("console.quest.dialog_line", speaker, text));

                if (i < lines.Count - 1)
                {
                    Console.ForegroundColor = ConsoleColor.DarkGray;
                    Console.Write(Localization.T("console.quest.press_enter"));
                    Console.ResetColor();
                    ConsoleInput.ReadLine();
                }
            }

            Console.WriteLine("\n" + new string('─', 61));
            string prompt = isReturn
                ? Localization.T("console.quest.return_confirm_prompt")
                : Localization.T("console.quest.accept_confirm_prompt");
            Console.Write(prompt);
            return (ConsoleInput.ReadLine()?.Trim().ToLower() ?? "") == "y";
        }

        private static string ResolveSpeakerConsole(string speaker, Character Character, Npc npc)
        {
            // Same as Wpf's QuestDialogPanelViewModel.ResolveSpeaker: the data says "player", and NPCs
            // speak with their localized name (the Console printed "player:" and the NPC's type).
            if (speaker == "player") return Character.Name;
            if (speaker == "npc")    return npc.ToString();
            if (speaker.StartsWith("npc:"))
            {
                string id = speaker[4..];
                return NpcService.TryGet(id, out var other) && other != null
                    ? other.ToString()
                    : id;
            }
            return speaker;
        }
    }
}
