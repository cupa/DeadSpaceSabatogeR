using DeadSpace.Gameplay.Enemies;
using DeadSpace.Gameplay.Level;
using System.Collections;
using DeadSpace.UI.Screens;
using DeadSpace.World;
using UnityEngine;
using UnityEngine.UIElements;

namespace DeadSpace.App
{
    /// <summary>
    /// The final fight (06_titan_reactor_01): the boss actor becomes the boss, the reactor's flip switch its
    /// control panel, and the "boss" broadcast wakes it. Each phase it starts saves a checkpoint; its cutscenes
    /// take the HUD away; the ending's credits finish the game.
    /// </summary>
    public sealed partial class GameBootstrap
    {
        private const string BossType = "boss";
        private const string BossTrigger = "boss";
        private const string ReactorNode = "env_reactor_base";

        private BossBrain _boss;

        private void SetUpBoss(LoadedLevel level, EnemyFactory factory)
        {
            _boss = null;
            ActorDefinition actor = null;
            foreach (var candidate in level.Root.GetComponentsInChildren<ActorDefinition>(includeInactive: true))
                if (candidate.TryGetComponentData("ObjectTypeComponent", out var type) && type["ExportObjectID"].AsString() == BossType)
                    actor = candidate;
            if (actor == null) return;

            BossReactor reactor = null;
            foreach (var node in level.Root.GetComponentsInChildren<Transform>(includeInactive: true))
            {
                if (node.name != ReactorNode) continue;
                reactor = node.gameObject.AddComponent<BossReactor>();
                NodeTrackPlayer flip = null;
                foreach (var part in node.GetComponentsInChildren<ActorDefinition>(includeInactive: true))
                    if ((part.Prefab ?? string.Empty).Contains(BossReactor.FlipPrefab) && part.TryGetComponentData("GroupComponent", out var group))
                        flip = NodeTrackPlayer.ForGroup(_assets.Models, group["FileName"].AsString(), group["GroupName"].AsString(), part.transform);
                reactor.Initialize(_player.transform, _sounds, flip);
                _scripting.Interaction.Add(reactor);
                break;
            }

            var encounters = _encounters;
            var events = _scripting.Events;
            _boss = factory.SpawnBoss(actor.transform.position, SceneFacing.Of(actor.transform), _player, reactor,
                () => encounters != null && encounters.BossWavesActive,
                () => encounters?.StartNextBossWave(),
                name => events.Send(name));
            _boss.transform.SetParent(_enemies.transform, worldPositionStays: true);
            foreach (var renderer in actor.GetComponentsInChildren<Renderer>(includeInactive: true)) renderer.enabled = false;
            _encounters.Boss = _boss;

            events.Broadcast += name =>
            {
                if (name == BossTrigger && _boss != null) _boss.Activate();
            };
            // GameObjectBoss::setPhase saves a checkpoint as each phase begins.
            _boss.PhaseStarted += _ => _checkpointDue = true;
            _boss.CutsceneChanged += on =>
            {
                _inScene = on;
                _hud.Root.style.display = on ? DisplayStyle.None : DisplayStyle.Flex;
            };
            _boss.CreditsDue += () => StartCoroutine(RollEndCredits());
            _boss.Won += OnBossWon;
        }

        private EndCredits _endCredits;

        /// <summary>
        /// LayerGameWorld::fadeToCredits: the scene fades to black over a second and the closing credits roll over
        /// it (Application::startCredits), the ending's last spoken line playing on under them with its subtitle;
        /// then the scene fades back in (returnFromCredits, state 1) for the line after them, and the game is won.
        /// </summary>
        private IEnumerator RollEndCredits()
        {
            var boss = _boss;
            yield return FadeTo(1f, FadeSeconds);
            if (boss == null || _changingLevel) yield break;
            _endCredits ??= new EndCredits(_layouts, _document.rootVisualElement);
            _endCredits.Root.BringToFront();
            _hud.SubtitleRoot.BringToFront();
            yield return _endCredits.Roll();
            _endCredits.Hide();
            if (boss == null || _changingLevel) yield break;
            // returnFromCredits sets the world's flag 0x40: the level's hallucination props are there.
            _encounters?.DementiaNodes?.Show(true);
            _afterCreditsFade = StartCoroutine(FadeTo(0f, FadeSeconds));
            yield return boss.FinishAfterCredits();
        }

        // The fade back in after the credits, stopped if the game ends before it is through.
        private Coroutine _afterCreditsFade;

        /// <summary>The ending is over, its credits rolled: the game is finished.</summary>
        private void OnBossWon()
        {
            if (_changingLevel) return;
            if (_afterCreditsFade != null) StopCoroutine(_afterCreditsFade);
            _afterCreditsFade = null;
            _hud.Root.style.display = DisplayStyle.Flex;
            OnLevelCompleted();
        }
    }
}
