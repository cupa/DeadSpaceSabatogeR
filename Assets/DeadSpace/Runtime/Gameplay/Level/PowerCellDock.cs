using DeadSpace.Gameplay.Player;
using UnityEngine;

namespace DeadSpace.Gameplay.Level
{
    /// <summary>
    /// A power cell socket (GameObjectPowerCellDock, scnobj_powercell_base). It can't be used by hand: a power cell
    /// (intobj_powercell_tele) carried on kinesis snaps in once it is held steady (the beam's holding state, 3) and
    /// where it is held comes within 1.5 m of its snap point (locator_interactive_01, Tweaks 0xda0 = 2.25 squared).
    /// A cell is held close, just out from Isaac's hands (<see cref="PlayerKinesis"/>), so he has to bring it right up
    /// to the socket. Then kinesis lets go (fireTelekinesis), and the socket fires its "use"
    /// triggers, which unlock its door or count it off its team (GameObjectPowerCellDock::onUpdate). A docked cell
    /// stays put (setInPowerCellDock).
    /// A dead cell (intobj_powercell_inactive_tele, object type 0x49) is lifted just the same and snaps into the
    /// socket the same way, but there the dock stops: kinesis keeps hold of it, no trigger fires and the door stays
    /// shut. Drawn more than 1.5 m away it comes back out; let go of while seated, it stays in the socket.
    /// </summary>
    public sealed class PowerCellDock : MonoBehaviour
    {
        public const string CellPrefab = "intobj_powercell_tele";
        public const string DeadCellPrefab = "intobj_powercell_inactive_tele";
        private const string SnapNode = "locator_interactive_01";
        private const float SnapDistance = 1.5f;

        private LevelTriggers _triggers;
        private PlayerKinesis _kinesis;
        private Transform _snap;
        private KinesisObject _docked;
        // A dead cell sitting in the socket.
        private KinesisObject _seated;
        private RigidbodyInterpolation _seatedInterpolation;

        public bool IsFilled => _docked != null;

        public void Initialize(LevelTriggers triggers, PlayerKinesis kinesis)
        {
            _triggers = triggers;
            _kinesis = kinesis;
            _snap = FindDeep(transform, SnapNode) ?? transform;
        }

        private static readonly System.Collections.Generic.HashSet<KinesisObject> Cells = new();

        /// <summary>Makes a liftable prop one of the level's power cells (GameObjectPowerCell).</summary>
        public static void MarkCell(KinesisObject prop, bool dead = false)
        {
            Cells.RemoveWhere(c => c == null);
            DeadCells.RemoveWhere(c => c == null);
            Cells.Add(prop);
            if (dead) DeadCells.Add(prop);
        }

        private static readonly System.Collections.Generic.HashSet<KinesisObject> DeadCells = new();

        public static bool IsCell(KinesisObject prop) => prop != null && Cells.Contains(prop);

        public static bool IsDeadCell(KinesisObject prop) => prop != null && DeadCells.Contains(prop);

        private void Update()
        {
            if (_docked != null || _kinesis == null) return;
            if (_seated != null)
            {
                // Only the cell sitting in it can be taken out; nothing else docks meanwhile.
                if (_seated == null || !_seated.Seated) _seated = null;
                else if (_kinesis.Held == _seated && Vector3.Distance(_kinesis.HoldPosition, _snap.position) > SnapDistance) Unseat();
                return;
            }
            if (!_kinesis.IsHolding) return;
            var held = _kinesis.Held;
            if (!IsCell(held) || !_kinesis.Settled || Vector3.Distance(_kinesis.HoldPosition, _snap.position) > SnapDistance) return;
            if (IsDeadCell(held))
            {
                Seat(held);
                return;
            }
            _kinesis.Drop();
            Dock(held);
            _triggers?.Fire(TriggerKind.Use);
        }

        private void Seat(KinesisObject cell)
        {
            _seated = cell;
            var body = cell.Body;
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
            _seatedInterpolation = body.interpolation;
            body.isKinematic = true;
            body.interpolation = RigidbodyInterpolation.None;
            cell.transform.SetPositionAndRotation(_snap.position, _snap.rotation);
            cell.Seated = true;
        }

        private void Unseat()
        {
            var cell = _seated;
            _seated = null;
            cell.Seated = false;
            cell.Body.isKinematic = false;
            cell.Body.interpolation = _seatedInterpolation;
        }

        private void Dock(KinesisObject cell)
        {
            _docked = cell;
            var body = cell.Body;
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
            body.isKinematic = true;
            body.interpolation = RigidbodyInterpolation.None;
            cell.transform.SetPositionAndRotation(_snap.position, _snap.rotation);
            // No longer something kinesis can lift (it stays in its socket).
            cell.enabled = false;
        }

        private static Transform FindDeep(Transform root, string name)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(includeInactive: true))
                if (t != root && t.name.StartsWith(name, System.StringComparison.OrdinalIgnoreCase)) return t;
            return null;
        }
    }
}
