using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace GiantNestLodge {
    internal static class LodgeInput {
        static Func<bool> visible;
        static float probeAfter;
        internal static BepInEx.Configuration.ConfigEntry<BepInEx.Configuration.KeyboardShortcut> ExportShortcut;
        internal static void Install(Harmony h) {
            Patch(h,AccessTools.Method(typeof(Awaken.TG.Main.Heroes.PlayerInput),"ProcessLateUpdate"),"GameInput");
            Patch(h,AccessTools.Method(typeof(Awaken.TG.MVC.UI.GameUI),"UpdateMousePosition"),"GameInput");
            var nativeCursor=AccessTools.TypeByName("Awaken.TG.Main.UI.Cursors.Cursor");
            if(nativeCursor!=null) Patch(h,AccessTools.Method(nativeCursor,"SetCursor"),"NativeCursor");
            Patch(h,AccessTools.Method(typeof(Awaken.TG.MVC.UI.GameUI),"PerformGUI"),"NativeGui");
            var player=AccessTools.TypeByName("Rewired.Player");
            if(player!=null) foreach(var m in player.GetMethods(BindingFlags.Instance|BindingFlags.Public|BindingFlags.DeclaredOnly)) {
                if(m.IsAbstract || m.ContainsGenericParameters || m.GetMethodBody()==null) continue;
                if((m.Name=="GetAxis"||m.Name=="GetAxisRaw") && m.ReturnType==typeof(float)) Patch(h,m,"Axis");
                if(m.Name.StartsWith("Get",StringComparison.Ordinal) && m.Name.Contains("Button") && m.ReturnType==typeof(bool)) Patch(h,m,"Button");
            }

        }
        static void Patch(Harmony h,MethodInfo target,string name) {
            if(target==null) return;
            try { h.Patch(target,prefix:new HarmonyMethod(typeof(LodgeInput),name)); }
            catch(Exception e) { LodgePlugin.Log.LogWarning("Optional input hook "+target.Name+": "+e.Message); }
        }
        internal static Type OptionalExplorerType(string name) {
            foreach(var assembly in AppDomain.CurrentDomain.GetAssemblies()) {
                if(!assembly.GetName().Name.StartsWith("UnityExplorer",StringComparison.OrdinalIgnoreCase)) continue;
                var type=assembly.GetType(name,false); if(type!=null) return type;
            }
            return null;
        }
        internal static bool ExplorerOpen() {
            return MenuVisible() || LodgePanel.StandaloneOpen;
        }
        internal static bool MenuVisible() {
            if(visible==null && Time.unscaledTime>=probeAfter) {
                probeAfter=Time.unscaledTime+10;
                var type=OptionalExplorerType("UnityExplorer.UI.UIManager");
                if(type!=null) {
                    var p=type.GetProperty("ShowMenu",BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic);
                    if(p!=null && p.PropertyType==typeof(bool) && p.GetGetMethod(true)!=null)
                        visible=(Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>),p.GetGetMethod(true));
                }
            }
            return visible!=null && visible();
        }
        static bool Suppress() { return LodgePanel.StandaloneOpen || LodgePanel.OpeningOrClosing() || MenuVisible(); }
        // The native cursor supplies its own transparent texture and decides lock state
        // at end of frame. Let its normal state machine restore the correct skin on close.
        static object deferredCursor;
        static string deferredName;
        static MethodBase nativeSetter;
        static bool NativeCursor(object __instance,string cursorName,MethodBase __originalMethod) {
            deferredCursor=__instance; deferredName=cursorName; nativeSetter=__originalMethod;
            return !LodgePanel.StandaloneOpen;
        }
        internal static void RestoreNativeCursor() {
            var cursor=deferredCursor as UnityEngine.Object;
            try {
                if(cursor && nativeSetter!=null) {
                    var cache=AccessTools.Field(cursor.GetType(),"_lastCursor");
                    if(cache!=null) cache.SetValue(cursor,string.Empty);
                    nativeSetter.Invoke(cursor,new object[]{deferredName});
                }
            } catch(Exception ex) { LodgePlugin.Log.LogWarning("Native cursor refresh: "+ex.GetBaseException().Message); }
            finally { deferredCursor=null; deferredName=null; nativeSetter=null; }
        }
        static bool NativeGui() { return !LodgePanel.StandaloneOpen && !LodgePanel.OpeningOrClosing(); }
        static bool GameInput() { return !Suppress(); }
        static bool Button(ref bool __result) { if(!Suppress()) return true; __result=false; return false; }
        static bool Axis(ref float __result) { if(!Suppress()) return true; __result=0; return false; }
        internal static bool MatchEvent(BepInEx.Configuration.KeyboardShortcut shortcut,Event e) {
            bool shift=false,ctrl=false,alt=false,cmd=false;
            foreach(var k in shortcut.Modifiers) {
                if(k==KeyCode.LeftShift || k==KeyCode.RightShift) shift=true;
                else if(k==KeyCode.LeftControl || k==KeyCode.RightControl) ctrl=true;
                else if(k==KeyCode.LeftAlt || k==KeyCode.RightAlt) alt=true;
                else if(k==KeyCode.LeftCommand || k==KeyCode.RightCommand) cmd=true;
                else if(!Input.GetKey(k)) return false;
            }
            return shift==e.shift && ctrl==e.control && alt==e.alt && cmd==e.command;
        }
        internal static bool ExportPressed() {
            return ExportShortcut.Value.MainKey!=KeyCode.None && ExportShortcut.Value.IsDown();
        }
    }
}
