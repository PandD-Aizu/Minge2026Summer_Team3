using System.Collections.Generic;
using UnityEngine;

namespace _Project.Scripts.Fishing
{
    /// <summary>赤ゑいが水面だけを通るための経路と着水先を調べる</summary>
    internal sealed class LargeRayWater
    {
        private const float Step = 1.5f;
        private readonly Renderer _surface;
        private readonly RaycastHit[] _hits = new RaycastHit[128];
        public float Height => _surface.bounds.center.y;

        /// <summary>水面の描画範囲を受け取る</summary>
        public LargeRayWater(Renderer surface) => _surface = surface;

        /// <summary>水面上で陸や遮蔽物に重ならない位置か調べる</summary>
        public bool IsWater(Vector3 point)
        {
            if (_surface == null) return false;
            var bounds = _surface.bounds;
            if (point.x < bounds.min.x || point.x > bounds.max.x || point.z < bounds.min.z || point.z > bounds.max.z) return false;
            var origin = new Vector3(point.x, Height + 20f, point.z);
            int count = Physics.RaycastNonAlloc(origin, Vector3.down, _hits, 19.93f, ~0, QueryTriggerInteraction.Ignore);
            if (count == _hits.Length) return false;
            for (int i = 0; i < count; i++)
            {
                var collider = _hits[i].collider;
                if (Ignore(collider) || collider.GetComponentInParent<PlayerInputReader>() != null) continue;
                return false;
            }
            return true;
        }

        /// <summary>主人公から遮られずに届く近くの水面を探す</summary>
        public bool TryFindCast(PlayerInputReader player, System.Predicate<Vector3> canApproach, out Vector3 point)
        {
            point = default;
            if (_surface == null || player == null || !player.IsGrounded) return false;
            Vector3 origin = player.transform.position;
            Vector3 eye = origin + Vector3.up * 1.2f;
            for (float radius = 2f; radius <= 8f; radius += 1f)
            {
                float best = float.PositiveInfinity;
                for (int i = 0; i < 16; i++)
                {
                    float angle = i * Mathf.PI * 2f / 16f;
                    Vector3 direction = new(Mathf.Sin(angle), 0f, Mathf.Cos(angle));
                    Vector3 candidate = origin + direction * radius;
                    candidate.y = Height + 0.03f;
                    if (!IsWater(candidate) || !ClearSight(eye, candidate + Vector3.up * 0.1f, player)) continue;
                    float score = -Vector3.Dot(player.transform.forward, direction);
                    if (score >= best || (canApproach != null && !canApproach(candidate))) continue;
                    best = score;
                    point = candidate;
                }
                if (!float.IsPositiveInfinity(best)) return true;
            }
            return false;
        }

        /// <summary>水面までの投射線に地形や壁がないか調べる</summary>
        private bool ClearSight(Vector3 from, Vector3 to, PlayerInputReader player)
        {
            Vector3 delta = to - from;
            int count = Physics.RaycastNonAlloc(from, delta.normalized, _hits, delta.magnitude, ~0, QueryTriggerInteraction.Ignore);
            if (count == _hits.Length) return false;
            for (int i = 0; i < count; i++)
            {
                var collider = _hits[i].collider;
                if (Ignore(collider) || collider.GetComponentInParent<PlayerInputReader>() == player) continue;
                return false;
            }
            return true;
        }

        /// <summary>水面自身の当たり判定を地形から除く</summary>
        private bool Ignore(Collider collider) => collider == null || collider.gameObject.scene != _surface.gameObject.scene
            || collider.transform == _surface.transform
            || collider.transform.IsChildOf(_surface.transform);

        /// <summary>線分全体が水面にあるか確認する</summary>
        public bool ClearSegment(Vector3 a, Vector3 b)
        {
            int samples = Mathf.Max(1, Mathf.CeilToInt(Vector3.Distance(a, b) / 0.75f));
            for (int i = 0; i <= samples; i++)
                if (!IsWater(Vector3.Lerp(a, b, i / (float)samples))) return false;
            return true;
        }

        /// <summary>陸を避けて水面上の経路を求める</summary>
        public bool TryPath(Vector3 start, Vector3 end, List<Vector3> path)
        {
            path.Clear();
            start.y = end.y = Height + 0.03f;
            if (ClearSegment(start, end)) { path.Add(end); return true; }
            if (!IsWater(start) || !IsWater(end)) return false;

            float minX = Mathf.Min(start.x, end.x) - 12f;
            float minZ = Mathf.Min(start.z, end.z) - 12f;
            int width = Mathf.CeilToInt((Mathf.Abs(start.x - end.x) + 24f) / Step) + 1;
            int height = Mathf.CeilToInt((Mathf.Abs(start.z - end.z) + 24f) / Step) + 1;
            if ((long)width * height > 20000) return false;
            int size = width * height;
            var state = new byte[size];
            var cost = new float[size];
            var parent = new int[size];
            var open = new List<int>();
            int Index(Vector3 p) => Mathf.Clamp(Mathf.RoundToInt((p.z - minZ) / Step), 0, height - 1) * width
                + Mathf.Clamp(Mathf.RoundToInt((p.x - minX) / Step), 0, width - 1);
            Vector3 Position(int i) => new(minX + i % width * Step, Height + 0.03f, minZ + i / width * Step);
            bool Valid(int i)
            {
                if (state[i] == 0) state[i] = IsWater(Position(i)) ? (byte)1 : (byte)2;
                return state[i] == 1 || state[i] == 3;
            }

            int NearestNode(Vector3 point)
            {
                int center = Index(point), cx = center % width, cz = center / width;
                int result = -1;
                float best = float.PositiveInfinity;
                for (int z = Mathf.Max(0, cz - 2); z <= Mathf.Min(height - 1, cz + 2); z++)
                for (int x = Mathf.Max(0, cx - 2); x <= Mathf.Min(width - 1, cx + 2); x++)
                {
                    int node = z * width + x;
                    float distance = (Position(node) - point).sqrMagnitude;
                    if (distance >= best || !Valid(node) || !ClearSegment(point, Position(node))) continue;
                    result = node;
                    best = distance;
                }
                return result;
            }

            int first = NearestNode(start), last = NearestNode(end);
            if (first < 0 || last < 0) return false;
            open.Add(first);
            parent[first] = -1;
            state[first] = 3;
            while (open.Count > 0)
            {
                int bestIndex = 0;
                float bestScore = float.PositiveInfinity;
                for (int i = 0; i < open.Count; i++)
                {
                    int node = open[i];
                    float score = cost[node] + Vector3.Distance(Position(node), end);
                    if (score < bestScore) { bestScore = score; bestIndex = i; }
                }
                int current = open[bestIndex];
                open.RemoveAt(bestIndex);
                if (current == last)
                {
                    for (int n = current; n >= 0; n = parent[n]) path.Add(Position(n));
                    path.Reverse();
                    path.Add(end);
                    // 見通せる点をまとめ、格子の角で魚影が折れ曲がるのを抑える
                    Vector3 anchor = start;
                    for (int i = 0; i < path.Count - 1;)
                    {
                        int far = path.Count - 1;
                        while (far > i && !ClearSegment(anchor, path[far])) far--;
                        if (far > i) path.RemoveRange(i, far - i);
                        anchor = path[i++];
                    }
                    return true;
                }
                int x = current % width, z = current / width;
                for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    if ((dx == 0 && dz == 0) || x + dx < 0 || x + dx >= width || z + dz < 0 || z + dz >= height) continue;
                    int next = current + dz * width + dx;
                    if (state[next] == 4 || !Valid(next)) continue;
                    if (dx != 0 && dz != 0 && (!Valid(current + dx) || !Valid(current + dz * width))) continue;
                    float nextCost = cost[current] + Step * (dx != 0 && dz != 0 ? 1.414214f : 1f);
                    if (state[next] == 3 && nextCost >= cost[next]) continue;
                    if (!ClearSegment(Position(current), Position(next))) continue;
                    if (state[next] != 3) open.Add(next);
                    state[next] = 3;
                    cost[next] = nextCost;
                    parent[next] = current;
                }
                state[current] = 4;
            }
            path.Clear();
            return false;
        }
    }
}
