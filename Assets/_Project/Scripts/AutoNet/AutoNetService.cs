using System;
using System.Collections.Generic;
using System.Linq;
using _Project.Scripts.Core;
using _Project.Scripts.Data;
using _Project.Scripts.Data.Fish;
using _Project.Scripts.Data.Tool;
using InventoryData;
using R3;
using SaveSettings;
using VContainer;
using VContainer.Unity;

namespace AutoNets
{
    /// <summary>各網の設置・捕獲・回収と全網共通の強化を管理する</summary>
    public sealed class AutoNetService : IInitializable, IDisposable
    {
        private const double Period = 7200;
        private const double SecondsPerDay = 86400;
        private readonly Inventory _inventory;
        private readonly EconomyAssets _assets;
        private readonly GameProgress _clock;
        private readonly Func<float> _random;
        private readonly Pool _day, _night;
        private readonly Subject<(int index, FishDefinition fish)> _caught = new();
        private readonly Subject<Unit> _changed = new();
        private IDisposable _subscription;
        private AutoNetState State => _inventory.Nets;
        public AutoNetSettings Settings => _assets.AutoNetSettings;
        public int Count => State.nets.Count;
        public int Level => State.level;
        public Observable<(int index, FishDefinition fish)> Caught => _caught;
        public Observable<Unit> Changed => _changed;

        private sealed class Pool
        {
            public readonly FishDefinition[] fish;
            public readonly float[] ranks;

            /// <summary>昼または夜の魚を同額同順位で並べる</summary>
            /// <param name="source">対象時間帯の全魚種</param><example>昼の普通魚からPoolを作る</example>
            public Pool(IEnumerable<FishDefinition> source)
            {
                fish = source.OrderBy(f => f.SellPrice).ToArray();
                var prices = fish.Select(f => f.SellPrice).Distinct().ToArray();
                ranks = fish.Select(f => prices.Length <= 1 ? 0f :
                    (float)Array.BinarySearch(prices, f.SellPrice) / (prices.Length - 1)).ToArray();
            }
        }

        /// <summary>ゲームで使う乱数を設定する</summary>
        /// <param name="inventory">共有所持品</param><param name="assets">経済設定</param><param name="clock">累積時計</param>
        /// <example>Rootで全シーンに共有する</example>
        [Inject]
        public AutoNetService(Inventory inventory, EconomyAssets assets, GameProgress clock)
            : this(inventory, assets, clock, () => UnityEngine.Random.value) { }

        /// <summary>検証用の乱数を指定して抽選器を構築する</summary>
        /// <param name="inventory">共有所持品</param><param name="assets">経済設定</param>
        /// <param name="clock">累積時計</param><param name="random">0から1の乱数</param>
        /// <example>固定乱数として() =&gt; 0fを渡す</example>
        public AutoNetService(Inventory inventory, EconomyAssets assets, GameProgress clock, Func<float> random)
        {
            _inventory = inventory;
            _assets = assets;
            _clock = clock;
            _random = random;

            // 売値の順位は購入やゲーム時刻に依存しない
            var fish = assets.Items.Items.OfType<FishDefinition>()
                .Where(f => !f.IsSpecialFishingOnly && f.ItemId != WeeklyRuleService.RedFishId);
            _day = new Pool(fish.Where(f => !f.IsAbnormal));
            _night = new Pool(fish.Where(f => f.IsAbnormal));
        }

        /// <summary>起動時と累積時計の更新時に全網を処理する</summary>
        /// <remarks>戻り値はなし</remarks>
        /// <example>Rootの初期化で一度呼ぶ</example>
        public void Initialize() => _subscription = _clock.GameSeconds.Subscribe(_ => ProcessTime());

        /// <summary>網の中身の総数を返す</summary>
        /// <param name="index">設置順の番号</param><returns>未回収の魚の合計</returns>
        /// <example>GetStoredCount(0)で最初の網を表示する</example>
        public int GetStoredCount(int index) => State.nets[index].fish.Sum(f => f.count);

        /// <summary>変更する網だけを後から置き換える作業用一覧を作る</summary>
        /// <returns>確定済みの網を参照する新しい一覧</returns><example>購入では末尾に空の網を加える</example>
        private AutoNetState CopyState() => new() { level = Level, nets = new List<AutoNetData>(State.nets) };

        /// <summary>購入数分の設置と支払いを一括で確定する</summary>
        /// <param name="quantity">設置数</param><param name="error">失敗理由</param>
        /// <returns>全数を設置できた場合true</returns><example>TryBuyNet(1, out error)</example>
        public bool TryBuyNet(int quantity, out string error)
        {
            error = "自動網の設置上限を超えている";
            if (Settings == null || quantity <= 0 || quantity > Settings.MaxNets - Count) return false;
            error = "自動網の価格が設定されていない";
            if (!(_assets.Items.FindById(AutoNetSettings.NetId) is ToolDefinition tool) || tool.PurchasePrice <= 0) return false;

            // 同時購入した網の周期は同じ時刻を起点にする
            var next = CopyState();
            double now = _clock.GameSeconds.CurrentValue;
            for (int i = 0; i < quantity; i++) next.nets.Add(new AutoNetData { origin = now, lastProcessed = now });
            if (!_inventory.TryCommitNets(next, null, (long)quantity * tool.PurchasePrice, out error)) return false;
            _changed.OnNext(Unit.Default);
            return true;
        }

        /// <summary>掟を反映した強化素材の必要数を返す</summary>
        /// <param name="baseCost">元の必要数</param>
        /// <returns>表示と支払いで共通の必要数</returns>
        /// <example>UpgradeCost(stage.wood)で必要な木材の数を調べる</example>
        public int UpgradeCost(int baseCost) => _clock.Rules?.UpgradeCost(baseCost) ?? baseCost;

        /// <summary>素材と表示時の段階を照合して全網を強化する</summary>
        /// <param name="expectedLevel">画面に表示した現在段階</param><param name="error">失敗理由</param>
        /// <returns>保存に成功すればtrue</returns><example>TryUpgrade(0, out error)</example>
        public bool TryUpgrade(int expectedLevel, out string error)
        {
            error = "自動網を設置してから強化できる";
            if (Count == 0) return false;
            error = "強化段階が変わったか、上限に達している";
            var stage = Settings.GetStage(Level + 1);
            if (expectedLevel != Level || stage == null) return false;

            // 素材と強化段階を同じスナップショットで確定する
            var costs = new Dictionary<int, int>
            {
                [AutoNetSettings.WoodId] = -UpgradeCost(stage.wood),
                [AutoNetSettings.StoneId] = -UpgradeCost(stage.stone)
            };
            var next = CopyState();
            next.level++;
            return _inventory.TryCommitNets(next, costs, 0, out error);
        }

        /// <summary>指定の網を空にして全魚種を所持品に加える</summary>
        /// <param name="index">対象の網番号</param><param name="collected">確定した魚種別の数</param>
        /// <returns>魚を回収した場合true</returns><example>接近中の網に対する入力で呼ぶ</example>
        public bool TryCollect(int index, out IReadOnlyDictionary<FishDefinition, int> collected)
        {
            collected = null;
            if (index < 0 || index >= Count) return false;
            var net = State.nets[index];
            if (net.fish.Count == 0) return false;

            // 魚だけを移し、端数時間は次の周期に引き継ぐ
            var next = CopyState();
            next.nets[index] = new AutoNetData { origin = net.origin, lastProcessed = net.lastProcessed };
            var result = net.fish.ToDictionary(f => (FishDefinition)_assets.Items.FindById(f.itemId), f => f.count);

            // 網の回収時だけ日次の釣果を加算し、保存できなかった場合は掟も元に戻す
            var rules = _clock.Rules;
            var before = rules?.Capture();
            rules?.RecordPassiveUse();
            foreach (var item in net.fish) rules?.RecordCatch(item.itemId, item.count);
            var changes = net.fish.ToDictionary(f => f.itemId, f => f.count);
            if (!_inventory.TryCommitNets(next, changes, 0, out _, rules?.Capture()))
            {
                if (before != null) rules.Restore(before);
                return false;
            }

            collected = result;
            _changed.OnNext(Unit.Default);
            return true;
        }

        /// <summary>売値の正規化順位から抽選の重みを求める</summary>
        /// <param name="rank">最安0から最高1までの順位</param><param name="progress">進行度</param>
        /// <param name="bias">進行度ごとの傾斜</param><returns>抽選に使う重み</returns>
        /// <example>Weight(1, 2, 0.35f)は約1.7を返す</example>
        public static double Weight(float rank, double progress, float bias) => 1 + progress * bias * rank;

        /// <summary>時間帯の魚を重み付きで一匹選ぶ</summary>
        /// <param name="pool">時間帯の候補</param><param name="progress">当日の進行度</param>
        /// <param name="rarity">捕獲時点の最高ランクの出現倍率</param>
        /// <param name="excluded">捕獲できない魚ID</param>
        /// <returns>選ばれた魚、候補がなければnull</returns><example>到来した周期ごとに呼ぶ</example>
        private FishDefinition Draw(Pool pool, double progress, float rarity, int? excluded)
        {
            double total = 0;
            FishDefinition last = null;
            for (int i = 0; i < pool.fish.Length; i++)
            {
                if (pool.fish[i].ItemId == excluded) continue;
                total += FishSpawnLottery.Weight(pool.fish[i], rarity) * Weight(pool.ranks[i], progress, Settings.ValueBiasPerProgress);
                last = pool.fish[i];
            }
            if (last == null) return null;

            // 乱数がちょうど1でも最後の有効候補を返す
            double target = _random() * total;
            for (int i = 0; i < pool.fish.Length; i++)
            {
                if (pool.fish[i].ItemId == excluded) continue;
                target -= FishSpawnLottery.Weight(pool.fish[i], rarity) * Weight(pool.ranks[i], progress, Settings.ValueBiasPerProgress);
                if (target < 0) return pool.fish[i];
            }
            return last;
        }

        /// <summary>到来済みの全周期と時計の巻き戻りを一回の保存にまとめる</summary>
        /// <returns>変更不要または保存成功ならtrue</returns><example>早送り直後に全網をまとめて更新する</example>
        public bool ProcessTime()
        {
            double now = _clock.GameSeconds.CurrentValue;
            // 本編の日数が始まる前もゲーム開始からの経過日数で抽選する
            double elapsedDays = Math.Floor(now / SecondsPerDay);
            AutoNetState next = null;
            List<(int index, FishDefinition fish)> catches = null;
            for (int i = 0; i < Count; i++)
            {
                var old = State.nets[i];
                if (now >= old.lastProcessed && now - old.lastProcessed < Period) continue;
                next ??= CopyState();

                // 起動で時計が戻った網は中身を保って起点を現在に合わせる
                if (now < old.lastProcessed)
                {
                    next.nets[i] = new AutoNetData { origin = now, lastProcessed = now, fish = old.fish };
                    continue;
                }

                // 確定前の捕獲は魚IDごとの作業用集計だけに加える
                int amount = 1;
                double progress = elapsedDays + _clock.CompletedFlagCount;
                for (int level = 1; level <= Level; level++)
                {
                    var stage = Settings.GetStage(level);
                    amount += stage.extraCatch;
                    progress += stage.valueBonus;
                }
                var counts = old.fish.ToDictionary(f => f.itemId, f => f.count);
                int total = GetStoredCount(i);
                double last = old.lastProcessed;
                while (now - last >= Period)
                {
                    last += Period;
                    // 早送りでも各周期の時刻で魚種・匹数・違反効果を一度だけ確定する
                    var rules = _clock.Rules;
                    float seconds = (float)last;
                    if (rules != null && (rules.NoFishAt(seconds) || rules.RollPassiveLossAt(seconds))) continue;
                    int hour = (int)(last % SecondsPerDay / 3600);
                    bool night = rules?.NightFishAt(seconds) ?? GameProgress.GetTimeOfDay(hour) == TimeOfDay.Night;
                    var pool = night ? _night : _day;
                    int? excluded = rules?.ActiveItemAt(WeeklyRuleEffect.ExcludeFish, seconds);
                    FishDefinition forced = null;
                    if (rules?.ActiveItemAt(WeeklyRuleEffect.OnlyFish, seconds) is int forcedId)
                    {
                        // 通常の昼夜抽選より指定魚を優先するが、専用魚は網では捕獲しない
                        forced = _assets.Items.FindById(forcedId) as FishDefinition;
                        if (forced == null || forced.IsSpecialFishingOnly || forcedId == WeeklyRuleService.RedFishId
                            || forcedId == excluded) continue;
                    }
                    else if (!pool.fish.Any(fish => fish.ItemId != excluded)) continue;

                    float rarity = rules?.RarityMultiplierAt(seconds) ?? 1f;
                    long quantity = (long)amount * (rules?.PassiveMultiplierAt(seconds) ?? 1);
                    if (total + quantity > int.MaxValue) return false;
                    total += (int)quantity;
                    for (int j = 0; j < quantity; j++)
                    {
                        var fish = forced ?? Draw(pool, progress, rarity, excluded);
                        counts.TryGetValue(fish.ItemId, out int count);
                        counts[fish.ItemId] = count + 1;
                        (catches ??= new()).Add((i, fish));
                    }
                }
                next.nets[i] = new AutoNetData { origin = old.origin, lastProcessed = last,
                    fish = counts.Select(p => new OwnedItemData { itemId = p.Key, count = p.Value }).ToList() };
            }

            // 全網の確定後にだけシーンへ表示を通知する
            if (next == null) return true;
            if (!_inventory.TryCommitNets(next, null, 0, out _)) return false;
            _changed.OnNext(Unit.Default);
            if (catches != null) foreach (var capture in catches) _caught.OnNext(capture);
            return true;
        }

        /// <summary>時計の購読と表示通知を解除する</summary>
        /// <remarks>戻り値はなし</remarks>
        /// <example>Rootの終了時に呼ぶ</example>
        public void Dispose()
        {
            _subscription?.Dispose();
            _caught.Dispose();
            _changed.Dispose();
        }
    }
}
