namespace DeadSpace.Gameplay.Enemies
{
    /// <summary>
    /// The swarm creatures one source let loose (SwarmGroup: a spawn zone's, or a pregnant's belly). When the
    /// source is spent and the last of them dies without any having leapt at Isaac, that is KILL_SWARM_NO_JUMP
    /// (SwarmGroup::removeSwarm).
    /// </summary>
    public sealed class SwarmGroup
    {
        private int _alive, _added;
        private bool _closed;
        private bool _leapt;
        private bool _reported;

        public void Add(SwarmBrain swarm)
        {
            if (swarm == null) return;
            _alive++;
            _added++;
            swarm.Leapt += _ => _leapt = true;
            swarm.Died += _ =>
            {
                _alive--;
                Check();
            };
        }

        /// <summary>The source will send no more (SwarmGroup::killPregnant).</summary>
        public void Close()
        {
            _closed = true;
            Check();
        }

        private void Check()
        {
            if (_reported || !_closed || _alive > 0 || _added == 0) return;
            _reported = true;
            if (!_leapt) GameStats.ReportSwarmClearedWithoutJump();
        }
    }
}
