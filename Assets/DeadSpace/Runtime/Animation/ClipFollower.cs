using UnityEngine;

namespace DeadSpace.Animation
{
    /// <summary>
    /// Keeps a second model's clip in step with a character's (a head swapped onto Isaac for the ending plays its own
    /// copy of his clip, GameObjectPlayable::switchToCarrieHead): the same clip, at the same time, every frame.
    /// </summary>
    public sealed class ClipFollower : MonoBehaviour
    {
        private CharacterAnimator _leader;
        private CharacterAnimator _follower;

        public void Follow(CharacterAnimator leader, CharacterAnimator follower)
        {
            _leader = leader;
            _follower = follower;
        }

        private void Update()
        {
            if (_leader == null || _follower == null) return;
            var clip = _leader.CurrentClip;
            if (clip != null) _follower.Scrub(clip, _leader.ClipTime, 0f);
        }
    }
}
