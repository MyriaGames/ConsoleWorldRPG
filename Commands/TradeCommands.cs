using Myria.ConsoleApp.Services;
using static Myria.ConsoleApp.Services.ConsoleHubClient;

namespace Myria.ConsoleApp.Commands
{
    public static class TradeCommands
    {
        private static TradeSnapshot? _lastSnap;
        private static string?        _partnerName;

        public static void OnTradeStarted(string partnerName)
        {
            _partnerName = partnerName;
            _lastSnap    = null;
            Console.ForegroundColor = ConsoleColor.Cyan;
            Console.WriteLine(Localization.T("console.trade.session_started", partnerName));
            Console.WriteLine(Localization.T("console.trade.help_in_session"));
            Console.ResetColor();
        }

        public static void OnTradeUpdated(TradeSnapshot snap)
        {
            _lastSnap = snap;
            PrintSnap(snap);
        }

        public static void OnTradeCompleted()
        {
            _partnerName = null;
            _lastSnap    = null;
            Console.ForegroundColor = ConsoleColor.Green;
            Console.WriteLine(Localization.T("console.trade.completed"));
            Console.ResetColor();
        }

        public static void OnTradeCancelled(string reason)
        {
            _partnerName = null;
            _lastSnap    = null;
            string msg = reason switch
            {
                "partner_offline"    => Localization.T("console.trade.cancelled_partner_offline"),
                "item_not_available" => Localization.T("console.trade.cancelled_item_unavailable"),
                "gold_not_available" => Localization.T("console.trade.cancelled_gold_unavailable"),
                _                    => Localization.T("console.trade.cancelled_generic")
            };
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine(Localization.T("console.trade.prefixed", msg));
            Console.ResetColor();
        }

        public static bool Handle(string input, Character character)
        {
            if (input == "trade")
            {
                Console.WriteLine(Localization.T("console.trade.help"));
                return true;
            }

            if (input == "trade accept" || input.StartsWith("trade accept "))
            {
                string arg = input.Length > 12 ? input[13..].Trim() : "";
                if (PendingProposal(arg) is not { } id)
                {
                    Console.WriteLine(Localization.T("console.trade.no_pending", arg));
                    return true;
                }
                ConsoleHubClient.AcceptTradeAsync(id).GetAwaiter().GetResult();
                ConsoleHubClient.PendingTradeProposals.Remove(id);
                return true;
            }

            if (input == "trade decline" || input.StartsWith("trade decline "))
            {
                string arg = input.Length > 13 ? input[14..].Trim() : "";
                if (PendingProposal(arg) is not { } id)
                {
                    Console.WriteLine(Localization.T("console.trade.no_pending", arg));
                    return true;
                }
                ConsoleHubClient.DeclineTradeAsync(id).GetAwaiter().GetResult();
                ConsoleHubClient.PendingTradeProposals.Remove(id);
                Console.WriteLine(Localization.T("console.trade.proposal_declined"));
                return true;
            }

            if (input.StartsWith("trade add item "))
            {
                string rest  = input[15..].Trim();
                string[] parts = rest.Split(' ');
                if (parts.Length == 0 || string.IsNullOrWhiteSpace(parts[0]))
                {
                    Console.WriteLine(Localization.T("console.trade.add_item_usage"));
                    return true;
                }
                int qty = 1;
                if (parts.Length > 1 && int.TryParse(parts[1], out int q)) qty = q;
                if (qty <= 0) { Console.WriteLine(Localization.T("console.trade.quantity_positive")); return true; }
                // A bag number, an id prefix or id+level (ItemPicker): the exact piece is offered -
                // by id alone the server took the first one with that id, whatever its upgrade.
                var item = ItemPicker.Resolve(parts[0], character);
                if (item is null) { Printer.PrintError(Localization.T("console.inventory.dont_have", parts[0])); return true; }
                ConsoleHubClient.AddTradeItemAsync(item, qty).GetAwaiter().GetResult();
                return true;
            }

            if (input.StartsWith("trade add gold "))
            {
                string amtStr = input[15..].Trim();
                if (!long.TryParse(amtStr, out long amount) || amount < 0)
                {
                    Console.WriteLine(Localization.T("console.trade.add_gold_usage"));
                    return true;
                }
                ConsoleHubClient.SetTradeGoldAsync(amount).GetAwaiter().GetResult();
                return true;
            }

            if (input.StartsWith("trade remove "))
            {
                string which = input[13..].Trim();
                if (string.IsNullOrWhiteSpace(which))
                {
                    Console.WriteLine(Localization.T("console.trade.remove_usage"));
                    return true;
                }
                var offered = FindOffered(which);
                if (offered is null) { Printer.PrintError(Localization.T("console.trade.not_offered", which)); return true; }
                ConsoleHubClient.RemoveTradeItemAsync(offered.ItemId, offered.UpgradeLevel, offered.CraftQuality).GetAwaiter().GetResult();
                return true;
            }

            if (input == "trade show")
            {
                if (_lastSnap is null)
                    Console.WriteLine(Localization.T("console.trade.no_active_session"));
                else
                    PrintSnap(_lastSnap);
                return true;
            }

            if (input == "trade confirm")
            {
                ConsoleHubClient.ConfirmTradeAsync().GetAwaiter().GetResult();
                Console.WriteLine(Localization.T("console.trade.marked_ready"));
                return true;
            }

            if (input == "trade cancel")
            {
                ConsoleHubClient.CancelTradeAsync().GetAwaiter().GetResult();
                return true;
            }

            // trade <playerName> — propose trade
            if (input.StartsWith("trade "))
            {
                string target = input[6..].Trim();
                if (string.IsNullOrWhiteSpace(target)) { Console.WriteLine(Localization.T("console.trade.propose_usage")); return true; }
                if (!ConsoleHubClient.IsConnected) { Console.WriteLine(Localization.T("console.common.not_connected")); return true; }
                ConsoleHubClient.ProposeTradeAsync(target).GetAwaiter().GetResult();
                Console.WriteLine(Localization.T("console.trade.proposal_sent", target));
                return true;
            }

            return false;
        }

        /// <summary>The proposal 'trade accept/decline [x]' means: by id, by proposer name, or - with
        /// nothing given - the only pending one (typing the id, a GUID, was the only way).</summary>
        private static string? PendingProposal(string arg)
        {
            var pending = ConsoleHubClient.PendingTradeProposals;
            if (arg.Length == 0) return pending.Count == 1 ? pending.Keys.First() : null;
            if (pending.ContainsKey(arg)) return arg;
            return pending.FirstOrDefault(kv => string.Equals(kv.Value, arg, StringComparison.OrdinalIgnoreCase)).Key;
        }

        /// <summary>id, plus "+level" for an upgraded piece - what 'trade remove' takes.</summary>
        private static string Label(TradeItem i) => i.UpgradeLevel > 0 ? $"{i.ItemId}+{i.UpgradeLevel}" : i.ItemId;

        /// <summary>The item in your own offer meant by 'trade remove': its id (prefix), optionally
        /// with "+level" to tell same-id pieces apart.</summary>
        private static TradeItem? FindOffered(string which)
        {
            var mine = _lastSnap?.MyItems ?? new List<TradeItem>();
            int? level = null;
            int plus = which.LastIndexOf('+');
            if (plus > 0 && int.TryParse(which[(plus + 1)..], out int l)) { level = l; which = which[..plus]; }
            var hits = mine.Where(i => i.ItemId.StartsWith(which, StringComparison.OrdinalIgnoreCase)
                                       && (level is null || i.UpgradeLevel == level)).ToList();
            return hits.Count == 1 ? hits[0] : null;   // several: the player adds "+level"
        }

        private static void PrintSnap(TradeSnapshot snap)
        {
            string partner = _partnerName ?? Localization.T("console.trade.default_partner_name");
            Console.WriteLine(Localization.T("console.trade.header", partner));
            Console.WriteLine(Localization.T("console.trade.your_offer"));
            if (snap.MyItems.Count == 0 && snap.MyGold == 0)
                Console.WriteLine(Localization.T("console.trade.nothing"));
            foreach (var i in snap.MyItems)
                Console.WriteLine(Localization.T("console.trade.item_line", Label(i), Localization.T(i.Name), i.Quantity));
            if (snap.MyGold > 0)
                Console.WriteLine(Localization.T("console.trade.gold_line", snap.MyGold));
            Console.WriteLine(Localization.T("console.trade.their_offer", partner));
            if (snap.TheirItems.Count == 0 && snap.TheirGold == 0)
                Console.WriteLine(Localization.T("console.trade.nothing"));
            foreach (var i in snap.TheirItems)
                Console.WriteLine(Localization.T("console.trade.item_line", Label(i), Localization.T(i.Name), i.Quantity));
            if (snap.TheirGold > 0)
                Console.WriteLine(Localization.T("console.trade.gold_line", snap.TheirGold));
            string myReady   = snap.ImReady      ? Localization.T("console.trade.ready")     : Localization.T("console.trade.not_ready");
            string theirRdy  = snap.TheyAreReady ? Localization.T("console.trade.ready")     : Localization.T("console.trade.not_ready");
            Console.WriteLine(Localization.T("console.trade.ready_line", myReady, partner, theirRdy));
            Console.WriteLine(Localization.T("console.trade.footer"));
        }
    }
}
