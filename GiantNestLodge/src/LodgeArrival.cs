using System;
using HarmonyLib;
using UnityEngine;
using Awaken.TG.Main.Heroes;
using Awaken.TG.Main.Heroes.Combat;
using Awaken.TG.Main.Heroes.MovementSystems;

namespace GiantNestLodge {
    // Arm from the native teleport completion. Loading can suspend movement for many frames.
    internal static class LodgeArrival {
        static Hero owner;
        static Vector3 arrival;
        static int remaining;
        static bool first,seedVelocity;
        static float expires;
        internal static void Install(Harmony h) {
            h.Patch(AccessTools.Method(typeof(HumanoidMovementBase),"Update"),
                prefix:new HarmonyMethod(typeof(LodgeArrival),"BeginWalk"));
            h.Patch(AccessTools.PropertyGetter(typeof(VHeroController),"HorizontalVelocity"),
                postfix:new HarmonyMethod(typeof(LodgeArrival),"ResumeVelocity"));
            h.Patch(AccessTools.Method(typeof(VHeroController),"PerformMoveStep"),
                prefix:new HarmonyMethod(typeof(LodgeArrival),"BeforeStep"),
                postfix:new HarmonyMethod(typeof(LodgeArrival),"AfterStep"));
        }
        internal static void Arm(Hero hero,Vector3 point) {
            owner=hero; arrival=point; remaining=3; first=true; seedVelocity=false; expires=Time.realtimeSinceStartup+60;
        }
        internal static void Clear() { owner=null; remaining=0; first=false; seedVelocity=false; }
        static bool Tracking() {
            if(owner==null) return false;
            if(!ReferenceEquals(owner,Hero.Current) || owner.HasBeenDiscarded || (Time.realtimeSinceStartup>expires && !Awaken.TG.Main.UI.TitleScreen.Loading.LoadingScreenUI.IsLoading) ||
                (owner.Coords-arrival).sqrMagnitude>4f) { Clear(); return false; }
            return true;
        }
        static void BeginWalk(HumanoidMovementBase __instance,float deltaTime) {
            if(!first || deltaTime<=0 || !Tracking() || !(__instance is DefaultMovement) || !ReferenceEquals(owner.MovementSystem,__instance)) return;
            expires=Time.realtimeSinceStartup+2f;
            first=false;
            var v=owner.VHeroController;
            LodgePlugin.Log.LogInfo("Exit handoff: carry="+v.additionalMoveVector.ToString("F3")+
                " slip="+v.slipFromAIVector.ToString("F3")+" vertical="+v.verticalVelocity+" cc="+v.Controller.velocity.ToString("F3"));
            v.additionalMoveVector=Vector3.zero; v.slipFromAIVector=Vector3.zero;
            v.isSlippingFromAI=false; v.verticalVelocity=0; v.hitNormal=Vector3.up; seedVelocity=true;
            Physics.SyncTransforms();
        }
        static void ResumeVelocity(VHeroController __instance,ref Vector3 __result) {
            if(seedVelocity && Tracking() && owner.VHeroController==__instance && owner.MovementSystem is DefaultMovement)
                __result=Vector3.zero;
        }
        static void BeforeStep(VHeroController __instance,ref Vector3 moveDelta,out Vector3? __state) {
            __state=null;
            if(first || !Tracking() || owner.VHeroController!=__instance) return;
            var walk=owner.MovementSystem as DefaultMovement;
            if(walk==null) { Clear(); return; }
            __state=__instance.Controller.transform.position;
            if(seedVelocity && !walk.IsPerformingAction && __instance.Input.MoveInput.sqrMagnitude<.0001f &&
                new Vector2(moveDelta.x,moveDelta.z).magnitude>Mathf.Max(.02f,Time.deltaTime*5f)) {
                LodgePlugin.Log.LogWarning("Exit rejected uncommanded initial walk delta "+moveDelta.ToString("F3"));
                moveDelta.x=0; moveDelta.z=0;
            }
        }
        static void AfterStep(VHeroController __instance,Vector3 moveDelta,Vector3? __state) {
            if(!__state.HasValue || owner==null) return;
            var cc=__instance.Controller;
            var actual=cc.transform.position-__state.Value;
            seedVelocity=false;
            var extra=actual-moveDelta; extra.y=0;
            // A blocked deliberate step has less travel than requested; leave it alone.
            var horizontal=new Vector2(actual.x,actual.z).magnitude;
            if(extra.magnitude>.045f && horizontal>new Vector2(moveDelta.x,moveDelta.z).magnitude+.045f) {
                Vector3 safe; string why;
                if(Resolve(owner,arrival,LodgePlugin.Instance.ExteriorBase,out safe,out why)) {
                    bool enabled=cc.enabled;
                    try { cc.enabled=false; cc.transform.position=safe; Physics.SyncTransforms(); }
                    finally { cc.enabled=enabled; }
                    cc.Move(Vector3.zero); seedVelocity=true;
                    __instance.ApplyTransformToTarget();
                    LodgePlugin.Log.LogWarning("Exit contact recovery at "+safe.ToString("F3")+" ("+why+")");
                }
            }
            LodgePlugin.Log.LogInfo("Exit step requested="+moveDelta.ToString("F3")+" actual="+actual.ToString("F3")+" at "+cc.transform.position.ToString("F3"));
            if(--remaining<=0) Clear();
        }
        internal static bool Resolve(Hero hero,Vector3 requested,Vector3 doorstep,out Vector3 point,out string reason) {
            Physics.SyncTransforms();
            if(Supported(hero,requested,out point,out reason)) return true;
            string original=reason;
            var right=LodgePlugin.Inward*Vector3.right;
            foreach(var p in new[]{doorstep,doorstep+right*.8f,doorstep-right*.8f,doorstep+right*1.5f,doorstep-right*1.5f}) {
                string failure;
                if(Supported(hero,p,out point,out failure)) { reason=original+"; using validated doorstep fallback "+point.ToString("F3"); return true; }
            }
            point=requested; reason=original+"; no supported doorstep nearby"; return false;
        }
        internal static bool Supported(Hero hero,Vector3 at,out Vector3 point,out string reason) {
            point=at; reason="Invalid arrival coordinates";
            if(!LayoutFile.Finite(at.x,at.y,at.z)) return false;
            if(LodgePlugin.Instance.InLegacyRoom(at,LodgePlugin.Instance.Lift)) {
                reason="Arrival lies inside the exterior shell"; return false;
            }
            reason="No hero controller";
            if(hero==null || !hero.VHeroController || !hero.VHeroController.Controller) return false;
            var cc=hero.VHeroController.Controller;
            var scale=cc.transform.lossyScale;
            float r=cc.radius*Mathf.Max(Mathf.Abs(scale.x),Mathf.Abs(scale.z));
            float half=Mathf.Max(r,cc.height*Mathf.Abs(scale.y)*.5f);
            Vector3 center=LodgePlugin.ExitFacing*Vector3.Scale(cc.center,scale);
            Vector3 foot=at+center-Vector3.up*half;
            float lift=0;
            foreach(var dir in new[]{Vector3.zero,Vector3.right,Vector3.left,Vector3.forward,Vector3.back}) {
                RaycastHit best=new RaycastHit(); float nearest=float.PositiveInfinity;
                foreach(var hit in Physics.RaycastAll(foot+dir*(r*.85f)+Vector3.up*.55f,Vector3.down,.96f,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore)) {
                    if(Ignore(hit.collider,hero) || Physics.GetIgnoreLayerCollision(cc.gameObject.layer,hit.collider.gameObject.layer) || hit.distance>=nearest) continue;
                    nearest=hit.distance; best=hit;
                }
                if(float.IsInfinity(nearest) || best.normal.y<Mathf.Max(.72f,Mathf.Cos(cc.slopeLimit*Mathf.Deg2Rad)) ||
                    Mathf.Abs(best.point.y-foot.y)>.30f) { reason="Insufficient walkable support under the controller footprint"; return false; }
                if(dir==Vector3.zero) lift=Mathf.Max(0,best.point.y+.025f-foot.y);
            }
            point=at+Vector3.up*lift;
            var middle=point+center;
            float clearance=r+Mathf.Max(.01f,cc.skinWidth);
            float axis=Mathf.Max(0,half-clearance);
            foreach(var c in Physics.OverlapCapsule(middle-Vector3.up*axis,middle+Vector3.up*axis,
                clearance,~0,QueryTriggerInteraction.Ignore)) {
                if(Ignore(c,hero) || Physics.GetIgnoreLayerCollision(cc.gameObject.layer,c.gameObject.layer) || Physics.GetIgnoreCollision(cc,c)) continue;
                reason="Controller capsule obstructed by "+c.name; return false;
            }
            reason="Clear supported arrival"; return true;
        }
        static bool Ignore(Collider c,Hero hero) {
            return c.gameObject.scene.name==LodgeScene.Name || c.transform.IsChildOf(hero.VHeroController.transform) ||
                (hero.MainView!=null && c.transform.IsChildOf(hero.MainView.transform));
        }
    }
}
