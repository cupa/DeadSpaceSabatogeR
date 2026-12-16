using System;
using System.Collections.Generic;
using DeadSpace.World;
using UnityEngine;

namespace DeadSpace.Gameplay.Level
{
    /// <summary>
    /// Portal culling (PortalCulling, GameWorld::updateViewCulling): the level's rooms and corridors ("env_" pieces)
    /// are sectors; a sector lying inside another is merged into it (mergeSectors). Door frames join the sectors they
    /// touch through a portal that closes with the door (findSectorsForCurrentPortals); sectors whose bounds touch
    /// (within 10 cm) are joined by an always-open portal (generateNonDoorPortals). The scene's culling helpers
    /// (DSCullComponent "SectorToSector" / "ObjectToSector") hand a piece to another sector. Each frame the sector
    /// holding a point 0.8 m below the camera (Tweaks 0x18 x 0.4) is drawn, and so is every sector reached from it
    /// through open portals in view (updateViewCullingInternal); the rest are not drawn. The outdoor sets
    /// (env_exterior, env_island), lift bases, quarantine and hallucination pieces are never culled, and with the camera in no sector
    /// the last one it was in still counts.
    /// </summary>
    [DefaultExecutionOrder(90)] // use this frame's camera pose after ThirdPersonCamera
    public sealed class SectorCulling : MonoBehaviour
    {
        // Sectors whose boxes come this close are joined. The original's 10 cm left rooms of 01_gov_03 (by the
        // Ripper) joined to nothing, never drawn from outside them.
        private const float PortalGap = 0.6f;
        private const float CameraDrop = 0.8f;
        private static readonly string[] NeverCulledModels = { ".m3g/env_exterior", ".m3g/env_island" };
        private static readonly string[] NeverCulledParts = { "_quarantine", "dementia" };

        /// <summary>
        /// On: the level is drawn as the original draws it, which matters where it relies on culling to hide what
        /// it never walled off (01_gov_03's tram platform looks across the open track pit at a far part of the
        /// level). Sectors here are bounding boxes, coarser than the original's portal data, so by default
        /// (<see cref="StrictView"/> off) every sector reachable through open portals is drawn whether or not the
        /// portal is in view, starting from every sector holding the camera: only what no open way leads to is hidden.
        /// </summary>
        public static bool Enabled { get; set; } = true;

        /// <summary>
        /// The original's test as well (a portal must be in view to see through it). Off: with boxes for sectors
        /// it hid rooms in plain view through open doorways until the camera crossed into them.
        /// </summary>
        public static bool StrictView { get; set; }


        private readonly List<Sector> _sectors = new();
        private readonly Plane[] _frustum = new Plane[6];
        private readonly Stack<Sector> _open = new();
        private Transform _root;
        private Sector _current;
        private bool _wasCulling;
        // The never-culled outdoors (exterior sets): not drawn by culling, only a place to look through doorways from.
        private readonly Sector _outside = new() { Name = "outside" };
        private bool _outdoors;

        public int SectorCount => _sectors.Count;

        public void Initialize(Transform root) => _root = root;

        // After the level's scripting has built its doors.
        private void Start()
        {
            if (_root != null) Build();
        }

        private void Build()
        {
            var byName = new Dictionary<string, Sector>(StringComparer.OrdinalIgnoreCase);
            var actors = new Dictionary<string, Transform>(StringComparer.OrdinalIgnoreCase);
            var doors = new List<(Door Door, Bounds Bounds)>();
            var helpers = new List<(string Child, string Parent)>();
            foreach (Transform top in _root)
            {
                var actor = top.GetComponent<ActorDefinition>();
                if (actor == null) continue;
                actors[top.name] = top;
                if (actor.TryGetComponentData("DSCullComponent", out var cull))
                    helpers.Add((cull["ChildName"].AsString(), cull["ParentName"].AsString()));
                var prefab = actor.Prefab ?? string.Empty;
                if (prefab.IndexOf(".m3g/env_", StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (prefab.IndexOf(".m3g/env_door_", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    if (top.GetComponent<Door>() is { } door && TryBounds(top, out var doorBounds)) doors.Add((door, doorBounds));
                    continue;
                }
                if (prefab.IndexOf("env_liftbase", StringComparison.OrdinalIgnoreCase) >= 0 || IsNeverCulled(prefab)) continue;
                if (!TryBounds(top, out var bounds)) continue;
                var sector = new Sector { Name = top.name, Bounds = bounds, Extent = bounds };
                sector.Volumes.Add(bounds);
                AddRenderers(sector, top);
                _sectors.Add(sector);
                byName[top.name] = sector;
            }

            MergeContained(byName);
            // Culling helpers hand a piece (a sector or an object) to another sector.
            foreach (var (child, parent) in helpers)
            {
                if (!byName.TryGetValue(parent, out var into)) continue;
                if (byName.TryGetValue(child, out var piece) && piece != into)
                {
                    Merge(into, piece, keepBounds: true);
                    foreach (var key in new List<string>(byName.Keys))
                        if (byName[key] == piece) byName[key] = into;
                }
                else if (actors.TryGetValue(child, out var item))
                {
                    AddRenderers(into, item);
                    if (TryBounds(item, out var itemBounds))
                    {
                        into.Extent.Encapsulate(itemBounds);
                        into.Volumes.Add(itemBounds);
                    }
                }
            }

            foreach (var (door, frame) in doors)
            {
                var near = frame;
                near.Expand(PortalGap * 2f);
                // A door joins the two sectors it stands between: the two its frame overlaps most. Joining every
                // sector its frame came near tied 01_gov_03's env_room_s_cap_1 to env_cor_s_05_1 through a door
                // that isn't theirs, and the open doorway between them was never joined.
                var touching = _sectors.FindAll(s => s.Extent.Intersects(near));
                touching.Sort((a, b) => Overlap(b.Extent, near).CompareTo(Overlap(a.Extent, near)));
                if (touching.Count >= 2) Link(touching[0], touching[1], frame, door);
                // A doorway with a sector on one side only opens on the outdoors (an airlock's inner door: its
                // chamber is part of the never-culled exterior set).
                else if (touching.Count == 1) Link(_outside, touching[0], frame, door);
            }
            for (var i = 0; i < _sectors.Count; i++)
                for (var j = i + 1; j < _sectors.Count; j++)
                {
                    var a = _sectors[i];
                    var b = _sectors[j];
                    if (a.Linked(b)) continue;
                    var ea = a.Extent;
                    var eb = b.Extent;
                    ea.Expand(PortalGap * 2f);
                    eb.Expand(PortalGap * 2f);
                    if (!ea.Intersects(eb)) continue;
                    Link(a, b, Intersection(ea, eb), null);
                }
            AssignObjects(doors);
            Debug.Log($"[SectorCulling] {_sectors.Count} sectors, {doors.Count} doorways, {helpers.Count} culling helpers, {_objects.Count} objects");
        }

        /// <summary>
        /// The level's other objects (props, doors, corpses, fans) go with the sector they stand in (the original's
        /// ObjectToSector; a door with the two it joins): from 01_gov_03's tram platform the props and doors of
        /// corridors 30-60 m off hung in the dark around the pit. Anything that can move (a kinesis prop, anything
        /// with a body) and anything in no sector stays drawn.
        /// </summary>
        private void AssignObjects(List<(Door Door, Bounds Bounds)> doors)
        {
            var owned = new HashSet<Renderer>();
            foreach (var sector in _sectors)
                foreach (var r in sector.Renderers) owned.Add(r);
            foreach (Transform top in _root)
            {
                if (top.GetComponent<ActorDefinition>() == null || top.GetComponentInChildren<Rigidbody>(true) != null) continue;
                var renderers = new List<Renderer>();
                foreach (var r in top.GetComponentsInChildren<Renderer>(includeInactive: true))
                    if (r is not ParticleSystemRenderer && !owned.Contains(r) && !NeverCulled(r.transform, top)) renderers.Add(r);
                if (renderers.Count == 0 || !TryBounds(top, out var bounds)) continue;
                var owners = new List<Sector>();
                if (top.GetComponent<Door>() is { } door)
                {
                    foreach (var sector in _sectors)
                        foreach (var portal in sector.Portals)
                            if (portal.Door == door && !owners.Contains(sector)) owners.Add(sector);
                    // A door opening on the outdoors is drawn from there too: from 06_titan_01's airlock chamber
                    // (no sector) the shut inner door was owned by the corridor beyond it alone and left a black hole.
                    foreach (var portal in _outside.Portals)
                        if (portal.Door == door && !owners.Contains(_outside)) owners.Add(_outside);
                }
                if (owners.Count == 0)
                    foreach (var sector in _sectors)
                        if (sector.Contains(bounds.center)) owners.Add(sector);
                // Standing between sectors (a frame in the gap between two boxes): every sector it touches.
                if (owners.Count == 0)
                {
                    var near = bounds;
                    near.Expand(PortalGap * 2f);
                    foreach (var sector in _sectors)
                        if (sector.Extent.Intersects(near)) owners.Add(sector);
                }
                if (owners.Count == 0) continue;
                _objects.Add(new CulledObject { Renderers = renderers.ToArray(), Owners = owners.ToArray() });
            }
        }

        private readonly List<CulledObject> _objects = new();

        private sealed class CulledObject
        {
            public Renderer[] Renderers;
            public Sector[] Owners;
            private bool _hidden;

            public void Show(bool shown)
            {
                if (_hidden == !shown) return;
                _hidden = !shown;
                foreach (var r in Renderers)
                    if (r != null) r.forceRenderingOff = _hidden;
            }

            public void Update()
            {
                var seen = false;
                foreach (var owner in Owners) seen |= owner.Seen;
                Show(seen);
            }
        }

        private static bool IsNeverCulled(string prefab)
        {
            foreach (var model in NeverCulledModels)
                if (prefab.IndexOf(model, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        private static void AddRenderers(Sector sector, Transform owner)
        {
            foreach (var renderer in owner.GetComponentsInChildren<Renderer>(includeInactive: true))
            {
                if (renderer is ParticleSystemRenderer || NeverCulled(renderer.transform, owner)) continue;
                sector.Renderers.Add(renderer);
            }
        }

        private static bool NeverCulled(Transform node, Transform owner)
        {
            for (var t = node; t != null && t != owner.parent; t = t.parent)
                foreach (var part in NeverCulledParts)
                    if (t.name.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        private static bool TryBounds(Transform owner, out Bounds bounds)
        {
            bounds = default;
            var any = false;
            foreach (var renderer in owner.GetComponentsInChildren<Renderer>(includeInactive: true))
            {
                if (renderer is ParticleSystemRenderer) continue;
                if (!any) bounds = renderer.bounds;
                else bounds.Encapsulate(renderer.bounds);
                any = true;
            }
            foreach (var solid in owner.GetComponentsInChildren<Collider>(includeInactive: true))
            {
                if (!any) bounds = solid.bounds;
                else bounds.Encapsulate(solid.bounds);
                any = true;
            }
            return any;
        }

        /// <summary>mergeSectors: a sector wholly inside another becomes part of it.</summary>
        private void MergeContained(Dictionary<string, Sector> byName)
        {
            for (var merged = true; merged;)
            {
                merged = false;
                for (var i = 0; i < _sectors.Count && !merged; i++)
                    for (var j = 0; j < _sectors.Count && !merged; j++)
                    {
                        if (i == j || !Contains(_sectors[i].Bounds, _sectors[j].Bounds)) continue;
                        var into = _sectors[i];
                        var piece = _sectors[j];
                        Merge(into, piece, keepBounds: true);
                        foreach (var key in new List<string>(byName.Keys))
                            if (byName[key] == piece) byName[key] = into;
                        merged = true;
                    }
            }
        }

        private void Merge(Sector into, Sector piece, bool keepBounds)
        {
            into.Renderers.AddRange(piece.Renderers);
            into.Volumes.AddRange(piece.Volumes);
            if (!keepBounds) into.Bounds.Encapsulate(piece.Bounds);
            // What it draws reaches this far, whichever box locates the camera: portals are found from this (a
            // room's walls and floor handed to its corner piece left the room joined to nothing).
            into.Extent.Encapsulate(piece.Extent);
            _sectors.Remove(piece);
        }

        private static bool Contains(Bounds outer, Bounds inner) =>
            outer.Contains(inner.min) && outer.Contains(inner.max);

        private static float Overlap(Bounds a, Bounds b)
        {
            var size = Vector3.Max(Vector3.zero, Vector3.Min(a.max, b.max) - Vector3.Max(a.min, b.min));
            return size.x * size.y * size.z;
        }

        private static Bounds Intersection(Bounds a, Bounds b)
        {
            var min = Vector3.Max(a.min, b.min);
            var max = Vector3.Min(a.max, b.max);
            var result = new Bounds();
            result.SetMinMax(min, Vector3.Max(min, max));
            return result;
        }

        private static void Link(Sector a, Sector b, Bounds box, Door door)
        {
            if (a == b || a.Linked(b)) return;
            var portal = new Portal { A = a, B = b, Box = box, Door = door };
            a.Portals.Add(portal);
            b.Portals.Add(portal);
        }

        private void LateUpdate()
        {
            var view = UnityEngine.Camera.main;
            var culling = Enabled && view != null && _sectors.Count > 0;
            if (culling)
            {
                var point = view.transform.position - view.transform.up * CameraDrop;
                // Out of every sector (the tram's tunnel, a ledge outside the boxes) it stays in the last one, as
                // updateCurrentSector does: dropping culling there showed every room through the tunnel's gaps.
                // It also looks on from the outdoors, through the doorways that open on it: the vacuum outside
                // 06_titan_01's airlocks is no sector, and the last room was the suit room at the first airlock, which
                // left the corridor past the second airlock's inner door black.
                var found = FindSector(point);
                _outdoors = found == null;
                _current = found ?? _current;
                culling = _current != null;
            }
            if (!culling)
            {
                if (_wasCulling)
                {
                    foreach (var sector in _sectors) sector.Show(true);
                    foreach (var item in _objects) item.Show(true);
                    CullEnemies(true);
                }
                _wasCulling = false;
                return;
            }
            _wasCulling = true;
            GeometryUtility.CalculateFrustumPlanes(view, _frustum);
            foreach (var sector in _sectors)
            {
                sector.Seen = false;
                sector.Narrowed = false;
                sector.Visits = 0;
            }
            _outside.Seen = _outdoors;
            _outside.Narrowed = false;
            _outside.Visits = 0;
            _outside.Window = FullView;
            _open.Clear();
            if (_outdoors) _open.Push(_outside);
            // Every sector holding the point starts the walk, not just one: box sectors overlap, and the camera
            // standing in two of them must see on from both.
            var at = view.transform.position - view.transform.up * CameraDrop;
            foreach (var sector in _sectors)
            {
                if (sector != _current && !sector.Contains(at)) continue;
                sector.Seen = true;
                sector.Window = FullView;
                _open.Push(sector);
            }
            while (_open.Count > 0)
            {
                var sector = _open.Pop();
                foreach (var portal in sector.Portals)
                {
                    var other = portal.A == sector ? portal.B : portal.A;
                    if (portal.Door != null && portal.Door.IsShut) continue;
                    // A doorway's box is its frame, true enough to test against the view as the original does; the
                    // joins between touching boxes are rough, and testing them hid rooms in plain view.
                    if ((StrictView || portal.Door != null) && !GeometryUtility.TestPlanesAABB(_frustum, portal.Box)) continue;
                    // updateViewCullingInternal narrows the view to each portal it looks through. Here only a doorway
                    // narrows it (from the rooms around the camera every join is passed as is), and past a doorway
                    // the joins must fall inside what the doorway shows: from 01_gov_03's tram platform the whole
                    // chain of corridors behind the open door was drawn and seen through the pit's dark gaps.
                    var narrows = portal.Door != null || sector.Narrowed;
                    var window = narrows ? Intersect(sector.Window, ScreenRect(view, portal.Box)) : sector.Window;
                    if (window.width <= 0f || window.height <= 0f) continue;
                    if (other.Seen)
                    {
                        if ((!other.Narrowed || Encloses(other.Window, window)) || other.Visits >= MaxVisits) continue;
                        window = Union(other.Window, window);
                    }
                    other.Seen = true;
                    other.Window = window;
                    other.Narrowed = narrows;
                    other.Visits++;
                    _open.Push(other);
                }
            }
            foreach (var sector in _sectors)
                if (!sector.Seen && sector.Portals.Count == 0)
                    sector.Seen = true; // a sector joined to nothing can't be judged: always drawn
            foreach (var sector in _sectors) sector.Show(sector.Seen);
            foreach (var item in _objects) item.Update();
            CullEnemies(false);
        }

        // Necromorphs go with the sector they are in now (a slasher standing in a corridor 35 m off showed in the
        // dark beyond the tram platform). One in no sector, or in any sector being drawn, is drawn.
        private readonly Dictionary<Enemies.NecromorphBody, (Renderer[] Renderers, bool Hidden)> _enemies = new();
        private readonly List<Enemies.NecromorphBody> _goneEnemies = new();

        private void CullEnemies(bool showAll)
        {
            foreach (var body in Enemies.NecromorphBody.All)
            {
                if (body == null) continue;
                var hide = false;
                if (!showAll)
                {
                    var anyHolds = false;
                    var seen = false;
                    var at = body.transform.position + Vector3.up;
                    foreach (var sector in _sectors)
                    {
                        if (!sector.Contains(at)) continue;
                        anyHolds = true;
                        if (sector.Seen) { seen = true; break; }
                    }
                    hide = anyHolds && !seen;
                }
                if (!_enemies.TryGetValue(body, out var state))
                {
                    if (!hide) continue;
                    state = (body.GetComponentsInChildren<Renderer>(includeInactive: true), false);
                }
                if (state.Hidden == hide) continue;
                foreach (var r in state.Renderers)
                    if (r != null) r.forceRenderingOff = hide;
                _enemies[body] = (state.Renderers, hide);
            }
            // Gone, or switched off (and so out of the list): shown again, in case it comes back.
            _goneEnemies.Clear();
            foreach (var pair in _enemies)
                if (pair.Key == null || !pair.Key.isActiveAndEnabled) _goneEnemies.Add(pair.Key);
            foreach (var body in _goneEnemies)
            {
                foreach (var r in _enemies[body].Renderers)
                    if (r != null) r.forceRenderingOff = false;
                _enemies.Remove(body);
            }
        }

        private static readonly Rect FullView = new(-0.5f, -0.5f, 2f, 2f);
        private const int MaxVisits = 4;
        // Rough joins and frames: what a portal shows is taken a little wider than its box projects to.
        private const float WindowMargin = 0.05f;

        /// <summary>Where a box falls on screen (viewport units), or the whole view if it reaches behind the camera.</summary>
        private static Rect ScreenRect(UnityEngine.Camera view, Bounds box)
        {
            var min = new Vector2(float.MaxValue, float.MaxValue);
            var max = new Vector2(float.MinValue, float.MinValue);
            for (var i = 0; i < 8; i++)
            {
                var corner = box.center + Vector3.Scale(box.extents, new Vector3((i & 1) * 2 - 1, ((i >> 1) & 1) * 2 - 1, ((i >> 2) & 1) * 2 - 1));
                var v = view.WorldToViewportPoint(corner);
                if (v.z <= 0.05f) return FullView;
                min = Vector2.Min(min, v);
                max = Vector2.Max(max, v);
            }
            return Rect.MinMaxRect(min.x - WindowMargin, min.y - WindowMargin, max.x + WindowMargin, max.y + WindowMargin);
        }

        private static Rect Intersect(Rect a, Rect b) =>
            Rect.MinMaxRect(Mathf.Max(a.xMin, b.xMin), Mathf.Max(a.yMin, b.yMin), Mathf.Min(a.xMax, b.xMax), Mathf.Min(a.yMax, b.yMax));

        private static Rect Union(Rect a, Rect b) =>
            Rect.MinMaxRect(Mathf.Min(a.xMin, b.xMin), Mathf.Min(a.yMin, b.yMin), Mathf.Max(a.xMax, b.xMax), Mathf.Max(a.yMax, b.yMax));

        private static bool Encloses(Rect outer, Rect inner) =>
            inner.xMin >= outer.xMin && inner.yMin >= outer.yMin && inner.xMax <= outer.xMax && inner.yMax <= outer.yMax;

        /// <summary>updateCurrentSector: the last sector if it still holds the point, else a neighbour, else any.</summary>
        private Sector FindSector(Vector3 point)
        {
            if (_current != null)
            {
                if (_current.Contains(point)) return _current;
                foreach (var portal in _current.Portals)
                {
                    var other = portal.A == _current ? portal.B : portal.A;
                    if (other.Contains(point)) return other;
                }
            }
            foreach (var sector in _sectors)
                if (sector.Contains(point)) return sector;
            return null;
        }

        private void OnDestroy()
        {
            foreach (var sector in _sectors) sector.Show(true);
            foreach (var item in _objects) item.Show(true);
        }

        private sealed class Sector
        {
            public string Name;
            public Bounds Bounds;
            public Bounds Extent;
            // Keep the actual pieces separate so a merged sector doesn't own the gaps between them.
            public readonly List<Bounds> Volumes = new();
            public readonly List<Renderer> Renderers = new();
            public readonly List<Portal> Portals = new();
            public bool Seen;
            // The part of the view it is seen through, and whether a doorway has narrowed that.
            public Rect Window;
            public bool Narrowed;
            public int Visits;
            private bool _hidden;

            public bool Contains(Vector3 point)
            {
                foreach (var volume in Volumes)
                    if (volume.Contains(point)) return true;
                return false;
            }

            public bool Linked(Sector other)
            {
                foreach (var portal in Portals)
                    if (portal.A == other || portal.B == other) return true;
                return false;
            }

            public void Show(bool shown)
            {
                if (_hidden == !shown) return;
                _hidden = !shown;
                foreach (var renderer in Renderers)
                    if (renderer != null) renderer.forceRenderingOff = _hidden;
            }

            public override string ToString() => Name;
        }

        private sealed class Portal
        {
            public Sector A, B;
            public Bounds Box;
            public Door Door;
        }
    }
}
