namespace DeadSpace.Gameplay.Enemies
{
    /// <summary>An enemy a stomp can hurt right now (GameObject::isStompable).</summary>
    public interface IStompable
    {
        bool IsStompable { get; }
    }
}
