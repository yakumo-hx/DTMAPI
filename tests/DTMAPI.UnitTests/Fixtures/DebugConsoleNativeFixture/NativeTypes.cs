using System.Runtime.CompilerServices;

public static partial class DolocAPI
{
    public static bool IsNormalState { get; set; } = true;
    public static DolocTown.BodyController agent { get; set; } = null!;

}

namespace DolocTown
{
    public sealed class AgentBehaviorSettings
    {
    }

    public sealed class AgentControllerState
    {
        public void UseTool(bool pressed)
        {
        }

        public void UseItem(bool pressed)
        {
        }

        private bool EnterUICheck(
            float deltaTime,
            AgentBehaviorSettings settings) =>
            false;
    }

    public sealed class BodyController
    {
        public float NativeMoveSpeed { get; set; } = 10f;
        public float MoveScaler { get; set; } = 0.35f;
        public float MoveSpeed
        {
            [MethodImpl(MethodImplOptions.NoInlining)]
            get => NativeMoveSpeed;
        }
    }
}
