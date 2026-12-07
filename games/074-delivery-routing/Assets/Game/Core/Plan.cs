using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using TileMotion;

namespace Game.Core
{
    /// <summary>車両の作業：注文を積む（出荷倉庫で）か、届ける（配送先で）。</summary>
    public readonly struct Job : IEquatable<Job>
    {
        private Job(int order, bool isPickup)
        {
            Order = order;
            IsPickup = isPickup;
        }

        public int Order { get; }

        public bool IsPickup { get; }

        public static Job Pickup(int order) => new(order, true);

        public static Job Deliver(int order) => new(order, false);

        /// <summary>作業の場所（サイト）。</summary>
        public int Site(DeliveryRound round) => IsPickup ? round.Orders[Order].Depot : round.Orders[Order].Customer;

        public bool Equals(Job other) => Order == other.Order && IsPickup == other.IsPickup;

        public override bool Equals(object? obj) => obj is Job other && Equals(other);

        public override int GetHashCode() => (Order * 2) + (IsPickup ? 1 : 0);

        public static bool operator ==(Job left, Job right) => left.Equals(right);

        public static bool operator !=(Job left, Job right) => !left.Equals(right);

        public override string ToString() => (IsPickup ? "積" : "届") + Order;
    }

    /// <summary>
    /// 配送の案：車両ごとの作業の列。車両は所属倉庫を出て、列の順に作業の場所へ寄り、最後に所属倉庫へ戻る。
    /// 続けて同じ場所の作業は 1 回の停車にまとまる（距離 0）。不変の値で、変更は新しい案を返す。
    /// 作るときに形の不変条件を確かめる：各注文の「積む」「届ける」はそれぞれ高々 1 つ、両方とも同じ車両、「届ける」には先に「積む」がある。
    /// 容量・全注文の割り当てなど「出発できるか」は <see cref="RouteEvaluator"/> が見る。
    /// </summary>
    public sealed class Plan
    {
        private readonly Job[][] _routes;

        private Plan(Job[][] routes)
        {
            _routes = routes;
            var vehicleOf = new Dictionary<int, int>();
            var picked = new HashSet<int>();
            var delivered = new HashSet<int>();
            for (var v = 0; v < routes.Length; v++)
            {
                foreach (var job in routes[v])
                {
                    if (job.Order < 0) { throw new ArgumentException($"注文の番号が負です（車両 {v}）。"); }
                    if (vehicleOf.TryGetValue(job.Order, out var owner) && owner != v)
                    {
                        throw new ArgumentException($"注文 {job.Order} の作業が 2 台に分かれています。");
                    }

                    vehicleOf[job.Order] = v;
                    if (job.IsPickup)
                    {
                        if (!picked.Add(job.Order)) { throw new ArgumentException($"注文 {job.Order} を 2 回積んでいます。"); }
                    }
                    else
                    {
                        if (!picked.Contains(job.Order)) { throw new ArgumentException($"注文 {job.Order} を積む前に届けています。"); }
                        if (!delivered.Add(job.Order)) { throw new ArgumentException($"注文 {job.Order} を 2 回届けています。"); }
                    }
                }
            }
        }

        public int VehicleCount => _routes.Length;

        public static Plan Empty(int vehicles)
        {
            if (vehicles < 1 || vehicles > RoutingConfig.MaxVehicles) { throw new ArgumentOutOfRangeException(nameof(vehicles)); }
            var routes = new Job[vehicles][];
            for (var v = 0; v < vehicles; v++) { routes[v] = Array.Empty<Job>(); }
            return new Plan(routes);
        }

        /// <summary>車両ごとの作業の列から作る（形が不正なら例外）。</summary>
        public static Plan FromRoutes(IReadOnlyList<IReadOnlyList<Job>> routes)
        {
            if (routes.Count < 1 || routes.Count > RoutingConfig.MaxVehicles) { throw new ArgumentOutOfRangeException(nameof(routes)); }
            var copy = new Job[routes.Count][];
            for (var v = 0; v < routes.Count; v++)
            {
                copy[v] = new Job[routes[v].Count];
                for (var i = 0; i < copy[v].Length; i++) { copy[v][i] = routes[v][i]; }
            }

            return new Plan(copy);
        }

        public ReadOnlyCollection<Job> Route(int vehicle) => Array.AsReadOnly(_routes[vehicle]);

        public int JobCount(int vehicle) => _routes[vehicle].Length;

        public Job JobAt(int vehicle, int index) => _routes[vehicle][index];

        /// <summary>注文の作業を持つ車両。どの車両にもなければ -1。</summary>
        public int VehicleOf(int order)
        {
            for (var v = 0; v < _routes.Length; v++)
            {
                foreach (var job in _routes[v])
                {
                    if (job.Order == order) { return v; }
                }
            }

            return -1;
        }

        public bool Contains(int vehicle, Job job) => Array.IndexOf(_routes[vehicle], job) >= 0;

        /// <summary>車両の列の末尾に作業を足す（形が崩れるなら例外）。</summary>
        public Plan Append(int vehicle, Job job) => Insert(vehicle, _routes[vehicle].Length, job);

        public Plan Insert(int vehicle, int index, Job job)
        {
            var routes = CopyRoutes();
            var list = new List<Job>(routes[vehicle]);
            list.Insert(index, job);
            routes[vehicle] = list.ToArray();
            return new Plan(routes);
        }

        /// <summary>車両の列の作業を外す。「積む」を外すと同じ注文の「届ける」も外す。</summary>
        public Plan RemoveAt(int vehicle, int index)
        {
            var job = _routes[vehicle][index];
            var routes = CopyRoutes();
            var list = new List<Job>(routes[vehicle]);
            list.RemoveAt(index);
            if (job.IsPickup) { list.Remove(Job.Deliver(job.Order)); }
            routes[vehicle] = list.ToArray();
            return new Plan(routes);
        }

        /// <summary>注文の作業を全て外す。</summary>
        public Plan Without(int order)
        {
            var routes = CopyRoutes();
            for (var v = 0; v < routes.Length; v++)
            {
                if (Array.Exists(routes[v], j => j.Order == order)) { routes[v] = Array.FindAll(routes[v], j => j.Order != order); }
            }

            return new Plan(routes);
        }

        /// <summary>車両の列を丸ごと差し替える。</summary>
        public Plan WithRoute(int vehicle, IReadOnlyList<Job> route)
        {
            var routes = CopyRoutes();
            routes[vehicle] = new Job[route.Count];
            for (var i = 0; i < route.Count; i++) { routes[vehicle][i] = route[i]; }
            return new Plan(routes);
        }

        public bool SameAs(Plan other)
        {
            if (other._routes.Length != _routes.Length) { return false; }
            for (var v = 0; v < _routes.Length; v++)
            {
                if (other._routes[v].Length != _routes[v].Length) { return false; }
                for (var i = 0; i < _routes[v].Length; i++)
                {
                    if (other._routes[v][i] != _routes[v][i]) { return false; }
                }
            }

            return true;
        }

        public uint Hash()
        {
            var hash = StateHash.Start();
            hash.Mix(_routes.Length);
            foreach (var route in _routes)
            {
                hash.Mix(route.Length);
                foreach (var job in route) { hash.Mix(job.GetHashCode()); }
            }

            return hash.Value;
        }

        public override string ToString()
        {
            var parts = new string[_routes.Length];
            for (var v = 0; v < _routes.Length; v++) { parts[v] = string.Join(" ", _routes[v]); }
            return string.Join(" | ", parts);
        }

        private Job[][] CopyRoutes()
        {
            var routes = new Job[_routes.Length][];
            for (var v = 0; v < routes.Length; v++) { routes[v] = _routes[v]; }
            return routes;
        }
    }

    /// <summary>人の編集が拒否された理由。拒否は案を変えない。</summary>
    public enum EditRefusal
    {
        None,
        UnknownVehicle,
        UnknownOrder,

        /// <summary>その注文は別の車両に割り当て済み。</summary>
        OtherVehicle,

        /// <summary>その注文はこの車両で積んで届けるところまで組み終えている。</summary>
        AlreadyPlanned,

        /// <summary>外す作業がない。</summary>
        NoSuchJob,
    }

    /// <summary>編集の結果。拒否なら <see cref="Plan"/> は元の案。</summary>
    public readonly struct EditResult
    {
        public EditResult(Plan plan, EditRefusal refusal)
        {
            Plan = plan;
            Refusal = refusal;
        }

        public Plan Plan { get; }

        public EditRefusal Refusal { get; }

        public bool Accepted => Refusal == EditRefusal.None;
    }

    /// <summary>
    /// 人の操作で案を変える規則。注文の札を押すと、選んだ車両の列の末尾に、まだなければ「積む」、積んであれば「届ける」を足す。
    /// 外すのは列の位置で指す（「積む」を外すと「届ける」も外れる）。
    /// </summary>
    public static class PlanEditor
    {
        public static EditResult AddNext(DeliveryRound round, Plan plan, int vehicle, int order)
        {
            if (vehicle < 0 || vehicle >= plan.VehicleCount) { return new EditResult(plan, EditRefusal.UnknownVehicle); }
            if (order < 0 || order >= round.Orders.Count) { return new EditResult(plan, EditRefusal.UnknownOrder); }
            var owner = plan.VehicleOf(order);
            if (owner >= 0 && owner != vehicle) { return new EditResult(plan, EditRefusal.OtherVehicle); }
            if (!plan.Contains(vehicle, Job.Pickup(order))) { return new EditResult(plan.Append(vehicle, Job.Pickup(order)), EditRefusal.None); }
            if (!plan.Contains(vehicle, Job.Deliver(order))) { return new EditResult(plan.Append(vehicle, Job.Deliver(order)), EditRefusal.None); }
            return new EditResult(plan, EditRefusal.AlreadyPlanned);
        }

        public static EditResult RemoveAt(Plan plan, int vehicle, int index)
        {
            if (vehicle < 0 || vehicle >= plan.VehicleCount) { return new EditResult(plan, EditRefusal.UnknownVehicle); }
            if (index < 0 || index >= plan.JobCount(vehicle)) { return new EditResult(plan, EditRefusal.NoSuchJob); }
            return new EditResult(plan.RemoveAt(vehicle, index), EditRefusal.None);
        }

        /// <summary>列の末尾の作業を外す。</summary>
        public static EditResult RemoveLast(Plan plan, int vehicle)
        {
            if (vehicle < 0 || vehicle >= plan.VehicleCount) { return new EditResult(plan, EditRefusal.UnknownVehicle); }
            return RemoveAt(plan, vehicle, plan.JobCount(vehicle) - 1);
        }
    }
}
