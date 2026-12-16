using System;
using System.Collections.Generic;
using UnityEngine;

namespace DeadSpace.Gameplay.Player
{
    /// <summary>
    /// Which of the four suits Isaac wears. The model carries all of them in one skinned mesh: suit N is the
    /// submeshes named "MESH_isaac_suit_body_0N" and "MESH_isaac_suit_helmet_0N" (each with its own RIG
    /// health bars and stasis gauge). The DLC module attachments (dlc_module_damage / _guard / _loot) show while
    /// their module is unlocked (GameObjectPlayable's setVisible on Settings::isModuleUnlocked).
    /// Works on a private copy of the mesh, so switching costs nothing per frame.
    /// </summary>
    public sealed class PlayerOutfit : MonoBehaviour
    {
        public const int SuitCount = 4;

        private const string BodyPrefix = "MESH_isaac_suit_body_";
        private const string HelmetPrefix = "MESH_isaac_suit_helmet_";

        private SkinnedMeshRenderer _skin;
        private Mesh _mesh;
        private int[][] _triangles;
        private int[] _suitOfSubmesh; // 1..4, or 0 for parts that are never shown
        private DlcModule?[] _moduleOfSubmesh;
        private bool[] _isHelmet;
        private bool _helmetOff;

        /// <summary>The helmet off, the head under it shown instead (the ending, GameObjectPlayable::switchToCarrieHead).</summary>
        public bool HelmetOff
        {
            get => _helmetOff;
            set
            {
                if (_helmetOff == value) return;
                _helmetOff = value;
                Wear(Suit);
            }
        }

        /// <summary>The suit being worn, 1..4.</summary>
        public int Suit { get; private set; }

        public event Action<int> SuitChanged;

        public void Initialize(SkinnedMeshRenderer skin, IReadOnlyList<string> submeshNames, int suit = 1)
        {
            _skin = skin;
            _mesh = Instantiate(skin.sharedMesh);
            _mesh.name = skin.sharedMesh.name + " (outfit)";
            skin.sharedMesh = _mesh;

            var count = _mesh.subMeshCount;
            _triangles = new int[count][];
            _suitOfSubmesh = new int[count];
            _moduleOfSubmesh = new DlcModule?[count];
            _isHelmet = new bool[count];
            for (var i = 0; i < count; i++)
            {
                _isHelmet[i] = i < submeshNames.Count && submeshNames[i] != null && submeshNames[i].StartsWith(HelmetPrefix, StringComparison.Ordinal);
                _triangles[i] = _mesh.GetTriangles(i);
                _suitOfSubmesh[i] = i < submeshNames.Count ? SuitOf(submeshNames[i]) : 0;
                _moduleOfSubmesh[i] = i < submeshNames.Count ? ModuleOf(submeshNames[i]) : null;
            }
            DlcModules.Changed += OnModuleChanged;
            Wear(suit);
        }

        /// <summary>Puts on suit 1..4.</summary>
        public void Wear(int suit)
        {
            suit = Mathf.Clamp(suit, 1, SuitCount);
            for (var i = 0; i < _triangles.Length; i++)
            {
                var module = _moduleOfSubmesh[i];
                var shown = module.HasValue ? DlcModules.IsUnlocked(module.Value) : _suitOfSubmesh[i] == suit && !(_helmetOff && _isHelmet[i]);
                _mesh.SetTriangles(shown ? _triangles[i] : Array.Empty<int>(), i, calculateBounds: false);
            }
            if (suit == Suit) return;
            Suit = suit;
            SuitChanged?.Invoke(suit);
        }

        /// <summary>The next suit, wrapping from 4 back to 1.</summary>
        public void WearNext() => Wear(Suit % SuitCount + 1);

        private void OnModuleChanged(DlcModule module) => Wear(Suit);

        private static DlcModule? ModuleOf(string submesh)
        {
            if (string.IsNullOrEmpty(submesh)) return null;
            if (submesh.Contains("dlc_module_damage")) return DlcModule.Attack;
            if (submesh.Contains("dlc_module_guard")) return DlcModule.Defense;
            if (submesh.Contains("dlc_module_loot")) return DlcModule.Loot;
            return null;
        }

        private void OnDestroy()
        {
            DlcModules.Changed -= OnModuleChanged;
            if (_mesh != null) Destroy(_mesh);
        }

        private static int SuitOf(string submesh)
        {
            if (string.IsNullOrEmpty(submesh)) return 0;
            string number = null;
            if (submesh.StartsWith(BodyPrefix, StringComparison.Ordinal)) number = submesh.Substring(BodyPrefix.Length);
            else if (submesh.StartsWith(HelmetPrefix, StringComparison.Ordinal)) number = submesh.Substring(HelmetPrefix.Length);
            return number != null && int.TryParse(number, out var suit) && suit >= 1 && suit <= SuitCount ? suit : 0;
        }
    }
}
