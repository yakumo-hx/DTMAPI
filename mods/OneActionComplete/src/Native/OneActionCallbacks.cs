using System;
using DolocTown;
using UnityEngine;

namespace Yuuka.DTMAPI.OneActionComplete
{
    internal static class OneActionCallbacks
    {
        internal static OneActionEngine Engine = null!;

        public static void ToolColliderHandleToolsPrefix(ItemTool ___currentTool, Collider2D other, out OneActionEngine.ToolHit? __state)
        {
            __state = null;
            try { __state = Engine.BeginToolHit(___currentTool, other); }
            catch (Exception ex) { Engine.ReportFailure(nameof(ToolColliderHandleToolsPrefix), ex); }
        }
        public static void ToolColliderHandleToolsPostfix(OneActionEngine.ToolHit? __state)
        {
            try { Engine.CompleteToolHit(__state); }
            catch (Exception ex) { Engine.ReportFailure(nameof(ToolColliderHandleToolsPostfix), ex); }
        }
        public static void AgentStateInteractExitPrefix(out OneActionEngine.FillAttempt? __state)
        {
            __state = null;
            try { __state = Engine.BeginEquipmentFill(); }
            catch (Exception ex) { Engine.ReportFailure(nameof(AgentStateInteractExitPrefix), ex); }
        }
        public static void AgentStateInteractExitPostfix(OneActionEngine.FillAttempt? __state)
        {
            try { Engine.CompleteEquipmentFill(__state); }
            catch (Exception ex) { Engine.ReportFailure(nameof(AgentStateInteractExitPostfix), ex); }
        }
    }
}
