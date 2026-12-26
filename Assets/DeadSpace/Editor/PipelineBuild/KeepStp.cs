using UnityEngine.Rendering;

namespace UnityEditor.Rendering
{
    /// <summary>
    /// Keeps STP's compute shaders in every build. The pipeline leaves them out unless a pipeline asset has STP chosen
    /// as it is built, but here the player chooses it in the game (Options > Graphics > Upscaler), and without them no
    /// frame draws. One stripper saying no is enough. It is part of the pipeline's own editor assembly (the .asmref
    /// beside it), because STP's resources are internal to it.
    /// </summary>
    class KeepStp : IRenderPipelineGraphicsSettingsStripper<STP.RuntimeResources>
    {
        public bool active => true;

        public bool CanRemoveSettings(STP.RuntimeResources resources) => false;
    }
}
