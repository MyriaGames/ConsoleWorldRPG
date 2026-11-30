using Myria.ConsoleApp.Services;
using static Myria.ConsoleApp.Services.ConsoleHubClient;

namespace Myria.ConsoleApp.Commands
{
    /// <summary>
    /// Player shops, on the realm's model (V02-019: the Console called hub methods that don't exist):
    /// a shop is opened in a city room, items are deposited into its storage, listed by giving them a
    /// price, unlisted or withdrawn again; buyers see only listed items. Everything goes by exact piece
    /// (id + upgrade state). Bag and gold changes arrive as CharacterUpdated, stock as MyShopUpdated.
    /// </summary>
    public static class ShopCommands
    {
        private static readonly object Sync = new();
        private static List<ShopStockItem> _myStock = new();
        // The last shop looked at with 'shop visit', so 'shop buy <n>' can refer to its numbers.
        private static string? _visitedOwner;
        private static List<ShopStockItem> _visitedStock = new();

        // ── Pushes ───────────────────────────────────────────────────────────

        public static void OnMyShopUpdated(List<ShopStockItem> items)
        {
            lock (Sync) _myStock = items;
        }

        public static void OnShopSale(string buyerName, string itemId, int qty, long paid, long fee)
        {
            Console.ForegroundColor = ConsoleColor.Green;
            Console.WriteLine(Localization.T("console.shop.sale_fee", buyerName, qty, ItemName(itemId), Format(paid - fee), Format(fee)));
            Console.ResetColor();
        }

        public static void OnShopError(string error)
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine(Localization.T("console.shop.prefixed", ErrorText(error)));
            Console.ResetColor();
        }

        public static void OnShopBuyResult(bool ok, string error, string itemId, int qty, long paid)
        {
            if (ok)
            {
                Console.ForegroundColor = ConsoleColor.Green;
                Console.WriteLine(Localization.T("console.shop.purchased", qty, ItemName(itemId), Format(paid)));
                Console.ResetColor();
            }
            else OnShopError(error);
        }

        // ── Commands ─────────────────────────────────────────────────────────

        public static bool Handle(string input, Character character)
        {
            if (input is "shop help")
            {
                Console.WriteLine(Localization.T("console.shop.help"));
                return true;
            }
            if (input is "shops")
            {
                ShowRoomShops();
                return true;
            }
            if (input != "shop" && !input.StartsWith("shop ")) return false;

            if (!ConsoleHubClient.IsConnected) { Console.WriteLine(Localization.T("console.common.not_connected")); return true; }

            string rest = input.Length > 5 ? input[5..].Trim() : "";
            string[] parts = rest.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            string verb = parts.Length > 0 ? parts[0].ToLowerInvariant() : "";

            switch (verb)
            {
                case "":
                case "list":
                    ShowMyShop();
                    return true;

                case "open":
                    // Answers with ShopOpened (room) + MyShopUpdated, or ShopError.
                    ConsoleHubClient.OpenShopAsync().GetAwaiter().GetResult();
                    return true;

                case "close":
                    // Stock goes back into the bag (CharacterUpdated); refused with ShopError when it doesn't fit.
                    ConsoleHubClient.CloseShopAsync().GetAwaiter().GetResult();
                    lock (Sync) _myStock = new();
                    return true;

                case "deposit":
                case "add":
                    Deposit(character, parts);
                    return true;

                case "price":
                    SetPrice(parts);
                    return true;

                case "unlist":
                    Unlist(parts);
                    return true;

                case "withdraw":
                case "remove":
                    Withdraw(parts);
                    return true;

                case "visit":
                    Visit(rest.Length > 6 ? rest[6..].Trim() : "");
                    return true;

                case "buy":
                    Buy(parts);
                    return true;

                default:
                    Console.WriteLine(Localization.T("console.shop.help"));
                    return true;
            }
        }

        /// <summary>shop deposit &lt;item&gt; [qty] [price] - into storage, listed at once with a price.</summary>
        private static void Deposit(Character character, string[] parts)
        {
            if (parts.Length < 2) { Console.WriteLine(Localization.T("console.shop.deposit_usage")); return; }
            var item = ItemPicker.Resolve(parts[1], character);
            if (item is null) { Printer.PrintError(Localization.T("console.inventory.dont_have", parts[1])); return; }

            int qty = 1;
            if (parts.Length > 2 && (!int.TryParse(parts[2], out qty) || qty <= 0 || qty > item.StackSize))
            { Console.WriteLine(Localization.T("console.shop.invalid_quantity")); return; }
            long? price = null;
            if (parts.Length > 3)
            {
                if (!long.TryParse(parts[3], out long p) || p <= 0) { Console.WriteLine(Localization.T("console.shop.invalid_price")); return; }
                price = p;
            }

            var (level, quality) = UpgradeStateOf(item);
            string name = Localization.T(item.Name);
            if (!ConsoleHubClient.DepositShopItemAsync(item, qty).GetAwaiter().GetResult())
                return;   // the reason came as ShopError
            Printer.PrintSuccess(Localization.T("console.shop.deposited", qty, name));
            if (price is long listed)
            {
                ConsoleHubClient.SetShopItemPriceAsync(item.Id, listed, level, quality).GetAwaiter().GetResult();
                Printer.PrintSuccess(Localization.T("console.shop.listed", name, Format(listed)));
            }
        }

        /// <summary>shop price &lt;n&gt; &lt;price&gt; - lists stock row n (or changes its price).</summary>
        private static void SetPrice(string[] parts)
        {
            if (parts.Length < 3 || StockRow(parts[1]) is not { } row) { Console.WriteLine(Localization.T("console.shop.price_usage")); return; }
            if (!long.TryParse(parts[2], out long price) || price <= 0) { Console.WriteLine(Localization.T("console.shop.invalid_price")); return; }
            ConsoleHubClient.SetShopItemPriceAsync(row.ItemId, price, row.UpgradeLevel, row.CraftQuality).GetAwaiter().GetResult();
            Printer.PrintSuccess(Localization.T("console.shop.listed", RowName(row), Format(price)));
        }

        /// <summary>shop unlist &lt;n&gt; - takes stock row n off sale; it stays in storage.</summary>
        private static void Unlist(string[] parts)
        {
            if (parts.Length < 2 || StockRow(parts[1]) is not { } row) { Console.WriteLine(Localization.T("console.shop.unlist_usage")); return; }
            ConsoleHubClient.UnlistShopItemAsync(row).GetAwaiter().GetResult();
            Printer.PrintSuccess(Localization.T("console.shop.unlisted", RowName(row)));
        }

        /// <summary>shop withdraw &lt;n&gt; [qty] - stock row n back into the bag (all of it by default).</summary>
        private static void Withdraw(string[] parts)
        {
            if (parts.Length < 2 || StockRow(parts[1]) is not { } row) { Console.WriteLine(Localization.T("console.shop.withdraw_usage")); return; }
            int qty = row.Quantity;
            if (parts.Length > 2 && (!int.TryParse(parts[2], out qty) || qty <= 0)) { Console.WriteLine(Localization.T("console.shop.invalid_quantity")); return; }
            int got = ConsoleHubClient.WithdrawShopItemAsync(row, qty).GetAwaiter().GetResult();
            if (got > 0) Printer.PrintSuccess(Localization.T("console.shop.withdrawn", got, RowName(row)));
        }

        private static void Visit(string ownerName)
        {
            if (string.IsNullOrWhiteSpace(ownerName))
            {
                // One shop here: visit it; otherwise list them.
                List<string> here;
                lock (CurrentRoomShops) here = CurrentRoomShops.ToList();
                if (here.Count != 1) { ShowRoomShops(); Console.WriteLine(Localization.T("console.shop.visit_usage")); return; }
                ownerName = here[0];
            }
            var listings = ConsoleHubClient.BrowseShopAsync(ownerName).GetAwaiter().GetResult();
            lock (Sync) { _visitedOwner = ownerName; _visitedStock = listings; }
            if (listings.Count == 0) { Console.WriteLine(Localization.T("console.shop.empty_or_closed", ownerName)); return; }

            Console.WriteLine(Localization.T("console.shop.visit_header", ownerName, listings.Count));
            for (int i = 0; i < listings.Count; i++)
                Console.WriteLine(Localization.T("console.shop.row_listed", i + 1, RowName(listings[i]), listings[i].Quantity, Format(listings[i].Price ?? 0)));
            Console.WriteLine(Localization.T("console.shop.buy_hint"));
        }

        /// <summary>shop buy &lt;n&gt; [qty] - from the shop last visited.</summary>
        private static void Buy(string[] parts)
        {
            string? owner; List<ShopStockItem> stock;
            lock (Sync) { owner = _visitedOwner; stock = _visitedStock; }
            if (owner is null) { Console.WriteLine(Localization.T("console.shop.visit_first")); return; }
            if (parts.Length < 2 || !int.TryParse(parts[1], out int n) || n < 1 || n > stock.Count)
            { Console.WriteLine(Localization.T("console.shop.buy_usage")); return; }
            int qty = 1;
            if (parts.Length > 2 && (!int.TryParse(parts[2], out qty) || qty <= 0)) { Console.WriteLine(Localization.T("console.shop.invalid_quantity")); return; }
            // Answers with ShopBuyResult; bag and gold come as CharacterUpdated.
            ConsoleHubClient.BuyFromShopAsync(owner, stock[n - 1], qty).GetAwaiter().GetResult();
        }

        // ── Display ──────────────────────────────────────────────────────────

        private static void ShowMyShop()
        {
            // Fresh from the server: MyShopUpdated only comes after a change made in this session.
            var stock = ConsoleHubClient.GetMyShopAsync().GetAwaiter().GetResult();
            lock (Sync) _myStock = stock;
            if (stock.Count == 0) { Console.WriteLine(Localization.T("console.shop.no_stock")); return; }
            Console.WriteLine(Localization.T("console.shop.my_stock_header", stock.Count));
            for (int i = 0; i < stock.Count; i++)
            {
                var row = stock[i];
                Console.WriteLine(row.Price is long price
                    ? Localization.T("console.shop.row_listed", i + 1, RowName(row), row.Quantity, Format(price))
                    : Localization.T("console.shop.row_stored", i + 1, RowName(row), row.Quantity));
            }
        }

        private static void ShowRoomShops()
        {
            List<string> here;
            lock (CurrentRoomShops) here = CurrentRoomShops.ToList();
            Console.WriteLine(here.Count == 0
                ? Localization.T("console.shop.none_here")
                : Localization.T("console.shop.here", string.Join(", ", here)));
        }

        /// <summary>Row n (1-based) of your own shop's stock as last listed.</summary>
        private static ShopStockItem? StockRow(string number)
        {
            lock (Sync)
            {
                if (_myStock.Count == 0) _myStock = ConsoleHubClient.GetMyShopAsync().GetAwaiter().GetResult();
                return int.TryParse(number, out int n) && n >= 1 && n <= _myStock.Count ? _myStock[n - 1] : null;
            }
        }

        private static string RowName(ShopStockItem row) =>
            ItemName(row.ItemId) + (row.UpgradeLevel > 0 ? $" +{row.UpgradeLevel}" : "");

        private static string ItemName(string itemId) =>
            ItemFactory.TryCreateItem(itemId, out var item) ? Localization.T(item.Name) : itemId;

        private static string Format(long bronze) => new Money(bronze).ToString();

        private static string ErrorText(string error) => error switch
        {
            "insufficient_gold"  => Localization.T("console.shop.error_insufficient_gold"),
            "insufficient_stock" => Localization.T("console.shop.error_insufficient_stock"),
            "no_shop"            => Localization.T("console.shop.error_no_shop"),
            "no_listing"         => Localization.T("console.shop.error_no_listing"),
            "shop_closed"        => Localization.T("console.shop.error_no_shop"),
            "inventory_full"     => Localization.T("console.shop.error_inventory_full"),
            "seller_full"        => Localization.T("console.shop.error_seller_full"),
            "item_unavailable"   => Localization.T("console.shop.error_no_listing"),
            "not_owned"          => Localization.T("console.shop.error_not_owned"),
            "not_a_city_room"    => Localization.T("console.shop.error_not_city"),
            "already_open"       => Localization.T("console.shop.error_already_open"),
            "storage_full"       => Localization.T("console.shop.error_storage_full"),
            "seal_not_listable"  => Localization.T("console.shop.error_seal_not_listable"),
            "not_in_storage"     => Localization.T("console.shop.error_no_listing"),
            "invalid_price"      => Localization.T("console.shop.invalid_price"),
            "invalid_qty"        => Localization.T("console.shop.invalid_quantity"),
            _                    => Localization.T("console.shop.error_generic", error)
        };
    }
}
