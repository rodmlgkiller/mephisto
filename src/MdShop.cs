using System;
using System.Collections.Generic;
using System.Linq;

namespace Mephisto
{
    // Buying in Mirror Dungeon shops (port of Charge-Grinder's shop.py): Skill 3 replacements for chosen sinners,
    // E.G.O gifts by keyword or by name, and fusions limited to the recipes the player picked.
    public sealed class MdShop
    {
        readonly Bot bot;
        readonly MdRun run;
        static readonly Rect BalanceArea = new Rect(857, 175, 99, 57);
        static readonly Rect Shelf = new Rect(809, 300, 942, 402);
        static readonly Pt FuseButton = new Pt(410, 580), KeywordButton = new Pt(469, 602), KeywordConfirm = new Pt(1194, 841);
        static readonly int[] HookX = { 1083, 1228, 1370, 1515 };

        StepConfig Cfg { get { return run.Config; } }

        public MdShop(Bot bot, MdRun run) { this.bot = bot; this.run = run; }

        public bool Wanted
        {
            get { return Cfg.ShopBuy || SkillSinners().Count > 0 || MdData.SplitNames(Cfg.ShopGifts).Count > 0 || MdData.SplitNames(Cfg.FuseRecipes).Count > 0; }
        }

        // What the step asks for in this shop, before leaving it.
        public void Visit(string super)
        {
            if (!Wanted) return;
            int start = Balance();
            Log.Info("  tienda: saldo " + (start >= 0 ? start.ToString() : "?"));
            bot.DebugShot("shop");
            try
            {
                var wantSkills = SkillSinners();
                bool skill = false;
                foreach (var s in wantSkills) if (BuySkill(s, super)) { skill = true; break; }
                if (!skill && wantSkills.Count > 0) Log.Info("  tienda: no hay cambio de skill para " + string.Join(", ", wantSkills.Select(Pretty)));
                BuyGifts();
                FuseRecipes(super);
            }
            catch (StopException) { throw; }
            catch (Exception e)
            {
                Log.Warn("  tienda: " + e.Message);
                bot.DebugShot("shop_error");
                BackToShop(super);
            }
        }

        // ---------------- balance ----------------
        // Cost balance from the digit templates (Charge-Grinder's balance()); -1 if unreadable.
        public int Balance()
        {
            int last = -2;
            for (int attempt = 0; attempt < 4; attempt++)
            {
                bot.Invalidate();
                // every digit template proposes positions; at each position the best score wins (9 vs 3 vs 0 look alike)
                var cands = new List<Tuple<int, int, double>>();
                for (int d = 9; d >= 0; d--)
                    foreach (var b in bot.FindAll("cost" + d, BalanceArea, new Look { Conf = 0.85, Rgb = true, Method = Method.SqDiffNormed, Nms = 7 }, 6))
                        cands.Add(Tuple.Create(d, b.Center.X, b.Score));
                var digits = new List<Tuple<int, int>>();
                foreach (var c in cands.OrderByDescending(c => c.Item3))
                    if (digits.All(e => Math.Abs(e.Item2 - c.Item2) > 8)) digits.Add(Tuple.Create(c.Item1, c.Item2));
                int v = -1;
                if (digits.Count > 0)
                {
                    v = 0;
                    foreach (var e in digits.OrderBy(e => e.Item2)) v = v * 10 + e.Item1;
                }
                // the number animates after a purchase: two equal reads in a row
                if (v >= 0 && v == last) return v;
                last = v;
                bot.Sleep(200);
            }
            return last >= 0 ? last : -1;
        }

        bool CanSpend(int atLeast = 0)
        {
            int b = Balance();
            return b < 0 || b > Math.Max(Cfg.ShopKeepCost, atLeast);
        }

        // ---------------- skill 3 ----------------
        List<string> SkillSinners()
        {
            var l = MdData.SplitNames(Cfg.ShopSkills).Select(s => s.ToUpperInvariant().Replace(" ", "").Replace("-", "")).ToList();
            if (l.Count == 0 && Cfg.HosMode) l.Add("RYOSHU");
            return l;
        }

        // Charge-Grinder's buy_skill3: the replacement offer ("...Ryōshū's S...") under a shelf item.
        bool BuySkill(string sinner, string super)
        {
            string tpl = sinner.ToLowerInvariant() + "_s3";
            if (!Assets.Has(tpl)) return false;
            if (!CanSpend(120)) return false;
            if (super == "shop" && (bot.Has("purchased") || bot.Has("cost", Assets.Region("purchased")))) return false; // already bought here
            var box = bot.Find(tpl, Assets.Region("buy_s3"), Look.Gray(0.85));
            if (!box.HasValue) return false;
            var c = box.Value.Center;
            if (!bot.ClickVerify(new Pt(c.X, c.Y - 120), () => bot.Has("replace"), 2, 3)) return false;
            bot.Click(1442, 497);
            bot.Click(1187, 798);
            if (!bot.WaitFor("connecting", 1.5))
            {
                bot.Click(953, 497);
                bot.Click(1187, 798);
                if (!bot.WaitFor("connecting", 2))
                {
                    bot.Click(772, 800); // cancel
                    bot.DebugShot("shop_skill");
                    Log.Warn("  tienda: no pude cambiar la skill de " + Pretty(sinner));
                    return false;
                }
            }
            Game.WaitConnecting(bot, 20);
            bot.Sleep(300);
            Log.Info("  tienda: Skill 3 para " + Pretty(sinner));
            return true;
        }

        // ---------------- gifts ----------------
        void BuyGifts()
        {
            var named = MdData.SplitNames(Cfg.ShopGifts).Where(Assets.Has).ToList();
            if (Cfg.ShopBuy) named.AddRange(run.KeywordInfo.Buy.Where(g => Assets.Has(g) && !named.Contains(g)));
            string kwIcon = run.KeywordInfo.Name;
            if (named.Count == 0 && !Cfg.ShopBuy) return;
            bool refreshed = false;
            for (int n = 0; n < 10; n++)
            {
                if (!CanSpend()) { Log.Info("  tienda: no gasto más (coste mínimo " + Cfg.ShopKeepCost + ")"); return; }
                var shelf = MaskedShelf();
                Pt? target = null;
                string what = null;
                foreach (var g in named)
                {
                    var b = bot.FindAll(g, Shelf, new Look { Conf = 0.83, Rgb = true, Comp = 0.75 }, 1, shelf);
                    if (b.Count > 0) { target = b[0].Center; what = g; break; }
                }
                if (target == null && Cfg.ShopBuy && Assets.Has(kwIcon))
                {
                    var b = bot.FindAll(kwIcon, Shelf, new Look { Conf = 0.8, Rgb = true, Method = Method.SqDiffNormed, Comp = 0.88 }, 1, shelf);
                    if (b.Count > 0) { target = b[0].Center; what = "regalo de " + kwIcon; }
                }
                if (target == null)
                {
                    // nothing of ours on sale: use the shop's refresh if it is free (Star of the Beginning grace)
                    if (refreshed || RefreshCost() != 0) return;
                    refreshed = true;
                    Log.Info("  tienda: refresco gratis");
                    bot.Click(RefreshButton);
                    Game.WaitConnecting(bot, 15);
                    bot.Sleep(800);
                    continue;
                }
                if (!Purchase(target.Value)) { Log.Info("  tienda: no se pudo comprar " + what + " (¿sin coste suficiente?)"); return; }
                Log.Info("  tienda: compro " + what);
            }
        }

        static readonly Pt RefreshButton = new Pt(1522, 190);

        // Cost shown under "Refresh": 0 with a free refresh (Star of the Beginning), else 50/90/150...; -1 if unreadable.
        // OCR does not read the lone small "0", so it is told apart by the width of the orange digits after the coin.
        int RefreshCost()
        {
            int w = DigitWidth(bot.Frame, new Rect(1497, 232, 70, 26));
            if (w <= 0) return -1;
            return w <= 16 ? 0 : 1;
        }

        internal static int DigitWidth(Img img, Rect r)
        {
            int min = int.MaxValue, max = -1;
            for (int x = r.X; x < r.X + r.W && x < img.W; x++)
            {
                int n = 0;
                for (int y = r.Y; y < r.Y + r.H && y < img.H; y++)
                {
                    int i = (y * img.W + x) * 3;
                    if (img.D[i + 2] > 180 && img.D[i + 1] > 90 && img.D[i] < 90) n++;
                }
                if (n >= 2) { min = Math.Min(min, x); max = Math.Max(max, x); }
            }
            return max < 0 ? 0 : max - min + 1;
        }

        // Shelf with the Skill slot and the sold items blacked out (Charge-Grinder's update_shelf).
        Img MaskedShelf()
        {
            bot.Invalidate();
            var img = bot.Frame.Clone();
            img.FillRect(new Rect(Shelf.X + 52, Shelf.Y + 33, 172, 162), 0);
            foreach (var key in new[] { "purchased", "cost" })
                foreach (var b in bot.FindAll(key, Shelf, new Look { Conf = 0.85, Rgb = true }, 20))
                    img.FillRect(new Rect(b.Center.X - 70, b.Center.Y - 25, 140, 175), 0);
            return img;
        }

        // Item → "Purchase" → server → "E.G.O Gift GET!" (Charge-Grinder's conf_gift).
        bool Purchase(Pt item)
        {
            bot.Click(item);
            var p = bot.FindStable("purchase", null, 2.5);
            if (!p.HasValue)
            {
                bot.DebugShot("shop_no_purchase");
                bot.Press("esc");
                bot.Sleep(400);
                return false;
            }
            bot.Click(p.Value.Center);
            Game.WaitConnecting(bot, 15);
            if (bot.Has("purchase"))
            {
                // the game refused (not enough Cost): close the panel
                bot.Press("esc");
                bot.Sleep(400);
                return false;
            }
            bot.WaitUntil(() => bot.Has("Confirm"), 2.5, null, 0.2);
            bot.WaitWhile(() => bot.Has("Confirm"), 4, () => bot.Press("space"), 0.5);
            return true;
        }

        // ---------------- fusion ----------------
        // Only the recipes the player allowed, and only when every part is owned and the result is not.
        void FuseRecipes(string super)
        {
            var recipes = MdData.SplitNames(Cfg.FuseRecipes).Select(MdData.RecipeFor).Where(r => r != null).ToList();
            if (recipes.Count == 0) return;
            for (int done = 0; done < 3; done++)
            {
                if (!OpenFuse(super)) return;
                Recipe pick = null;
                var have = Owned(recipes.SelectMany(r => r.Parts.Concat(new[] { r.Result })).Distinct().ToList());
                foreach (var r in recipes)
                    if (!have.Contains(r.Result) && r.Parts.All(have.Contains)) { pick = r; break; }
                if (pick == null) { BackToShop(super); return; }
                Log.Info("  tienda: fusión " + pick);
                SetKeyword(pick.Keyword);
                foreach (var part in pick.Parts)
                    if (!ClickOwned(part)) { Log.Warn("  fusión: no encuentro " + part); BackToShop(super); return; }
                FuseSelected();
                BackToShop(super);
            }
        }

        bool OpenFuse(string super)
        {
            if (bot.Has("fuse")) return true;
            if (!bot.ClickVerify(FuseButton, () => bot.Has("fuse"), 2, 3)) { bot.DebugShot("shop_fuse"); return false; }
            bot.Sleep(300);
            return true;
        }

        void SetKeyword(string keyword)
        {
            if (!bot.ClickVerify(KeywordButton, () => bot.Has("keywordSel"), 2, 3)) return;
            bot.MoveTo(605, 612);
            for (int i = 0; i < 3; i++)
            {
                bot.ClickIf("re" + keyword, Assets.Region("affinity!"), Look.Color(0.85));
                bot.Click(KeywordConfirm);
                bot.Sleep(300);
                if (!bot.Has("notSelected")) return;
                bot.ClickVerify(KeywordButton, () => bot.Has("keywordSel"), 2, 3);
            }
        }

        // Gift ids visible on the fuse shelf, page by page.
        HashSet<string> Owned(List<string> ids)
        {
            var have = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            ShelfTop();
            for (int page = 0; page < 6; page++)
            {
                foreach (var id in ids)
                    if (!have.Contains(id) && Assets.Has(id) && bot.Has(id, Assets.Region("fuse_shelf"), Look.Color(0.85))) have.Add(id);
                if (!ShelfDown()) break;
            }
            ShelfTop();
            return have;
        }

        bool ClickOwned(string id)
        {
            ShelfTop();
            for (int page = 0; page < 6; page++)
            {
                var b = bot.Find(id, Assets.Region("fuse_shelf"), Look.Color(0.85));
                if (b.HasValue)
                {
                    bot.Click(b.Value.Center);
                    bot.Sleep(250);
                    return true;
                }
                if (!ShelfDown()) break;
            }
            return false;
        }

        void ShelfTop()
        {
            for (int i = 0; i < 6; i++)
            {
                var before = bot.Gray.Crop(Assets.Region("fuse_shelf")).Resize(79, 48);
                int x = HookX[new Random().Next(HookX.Length)];
                bot.Drag(x, 480, x, 780, 120);
                bot.Sleep(400);
                if (!Moved(before)) return;
            }
        }

        bool ShelfDown()
        {
            var before = bot.Gray.Crop(Assets.Region("fuse_shelf")).Resize(79, 48);
            int x = HookX[new Random().Next(HookX.Length)];
            bot.Drag(x, 480, x, 340, 300);
            bot.Sleep(450);
            return Moved(before);
        }

        bool Moved(Img before)
        {
            bot.Invalidate();
            var after = bot.Gray.Crop(Assets.Region("fuse_shelf")).Resize(79, 48);
            double d = 0;
            for (int i = 0; i < before.D.Length; i++) d += Math.Abs(before.D[i] - after.D[i]);
            return d / before.D.Length > 2;
        }

        // Charge-Grinder's fuse_selected: Fuse → ✓ Confirm → result popup.
        void FuseSelected()
        {
            bot.WaitUntil(() => bot.Has("Confirm.2"), 2, () => { if (bot.Has("fuse")) bot.Click(1197, 876); }, 0.6);
            bot.WaitUntil(() => bot.Has("Confirm"), 2, () => { if (bot.Has("Confirm.2")) bot.Press("space"); }, 0.6);
            Game.WaitConnecting(bot, 15);
            bot.WaitWhile(() => bot.Has("Confirm"), 4, () => bot.Press("space"), 0.4);
        }

        // Close panels until the shop itself is back.
        void BackToShop(string super)
        {
            for (int i = 0; i < 3 && !bot.Has(super); i++)
            {
                bot.Press("esc");
                bot.Sleep(500);
            }
        }

        static string Pretty(string key)
        {
            int i = Array.IndexOf(Assets.SinnerNames, key);
            return i >= 0 && i < SinnerPicker.Labels.Length ? SinnerPicker.Labels[i] : key;
        }
    }
}
