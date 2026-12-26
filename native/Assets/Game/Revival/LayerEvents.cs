// REVIVAL: screen events for the revival modules. LayerManager (enter/pause/resume/exit) and BaseLayer.OnDestroy call
// LayerEvents.Layer, which raises them into Core.RevivalHooks (Revival.Game.Core):
//   LayerEnter   a screen/dialog opened: after its own OnEnter + OnRegisterEvent, in the same frame, before it is drawn
//   LayerPause   a screen was covered by another one
//   LayerResume  a screen is on top again
//   LayerExit    a screen closed (its GameObject is destroyed at the end of the frame)
//   LayerDestroy a screen's GameObject is being destroyed
// name = the layer's prefab name (e.g. "UI_Lobby_Main_Prefab"). Scene events (SceneLoaded) come from RevivalHooks itself.
using UnityEngine;

namespace Revival.Game
{
    public static class LayerEvents
    {
        public static void Layer(string evt, Component layer)
        {
            if (layer == null) return;
            string name = layer.gameObject.name;
            if (name.EndsWith("(Clone)")) name = name.Substring(0, name.Length - "(Clone)".Length);
            Core.RevivalHooks.Raise("Layer" + evt, name, layer.gameObject);
        }
    }
}
