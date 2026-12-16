using UnityEngine;

namespace DeadSpace.Gameplay.Level
{
    /// <summary>
    /// What Interact would do, as string table ids (or plain text where the game has no string): a verb and an
    /// optional object, e.g. PICKUP + ITM_PLASMASAW → "Pick Up Plasma Saw".
    /// </summary>
    public readonly struct InteractPrompt
    {
        public readonly string Verb;
        public readonly string Object;

        public InteractPrompt(string verb, string obj = null)
        {
            Verb = verb;
            Object = obj;
        }
    }

    /// <summary>Something the Interact action can use: a control panel, a locker, a lift button, an item...</summary>
    public interface IInteractable
    {
        /// <summary>Where the player has to be near (a panel, not the object's pivot).</summary>
        Vector3 InteractPosition { get; }

        /// <summary>The object as a whole: hitting any of its parts doesn't count as a wall in the way.</summary>
        Transform Owner { get; }

        /// <summary>What Interact does, for the on-screen prompt.</summary>
        InteractPrompt Prompt { get; }

        bool CanInteract { get; }

        void Interact();
    }
}
