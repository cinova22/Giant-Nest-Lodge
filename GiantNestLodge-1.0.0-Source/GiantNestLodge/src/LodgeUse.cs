using System;
using System.Collections.Generic;
using UnityEngine;
using Awaken.TG.Main.Fights;
using Awaken.TG.Main.Heroes;
using Awaken.TG.Main.Heroes.Interactions;
using Awaken.TG.Main.Locations.Actions;

namespace GiantNestLodge {
    // Same interaction interfaces used by the game's own furniture slot collider.
    sealed class LodgeUse : MonoBehaviour,IInteractableWithHeroProvider,IInteractableWithHero,IHeroAction {
        string title,verb;
        Action<Hero> activate;
        internal bool hideWithProp;
        internal BoxCollider aimBounds;
        internal static void Bind(GameObject obj,string title,string verb,Action<Hero> action) {
            var target=obj.AddComponent<LodgeUse>();
            target.title=title; target.verb=verb; target.activate=action;
            var interaction=obj.GetComponent<InteractionObject>();
            if (!interaction) interaction=obj.AddComponent<InteractionObject>();
            InteractionObject.SetupForInteraction(interaction);
        }
        public bool Interactable { get { if(!isActiveAndEnabled || activate==null) return false;
            // Vanilla can retry the centre ray as a sphere cast. Require a centre-ray
            // hit on the fitted stash box for this one prompt.
            if(!aimBounds) return true;
            var camera=Camera.main;
            if(!camera) return true;
            RaycastHit hit;
            var ray=camera.ViewportPointToRay(new Vector3(.5f,.5f,0));
            return aimBounds.Raycast(ray,out hit,camera.farClipPlane) || aimBounds.ClosestPoint(ray.origin)==ray.origin; } }
        public IInteractableWithHero InteractableWithHero { get { return this; } }
        IInteractableWithHero IInteractableWithHeroProviderComplex.InteractableWithHero(Collider collider) { return this; }
        public string DisplayName { get { return title; } }
        public GameObject InteractionVSGameObject { get { return gameObject; } }
        public Vector3 InteractionPosition { get { return transform.position; } }
        public bool IsValidAction { get { return Interactable; } }
        public bool IsIllegal { get { return false; } }
        public string DefaultActionName { get { return verb; } }
        public InfoFrame ActionFrame { get { return new InfoFrame(verb,true); } }
        public InfoFrame InfoFrame1 { get { return InfoFrame.Empty; } }
        public InfoFrame InfoFrame2 { get { return InfoFrame.Empty; } }
        public IEnumerable<IHeroAction> AvailableActions(Hero hero) { yield return this; }
        public IHeroAction DefaultAction(Hero hero) { return this; }
        public IHeroInteractionUI InteractionUIToShow(IInteractableWithHero obj) { return new HeroInteractionUI(obj); }
        public ActionAvailability GetAvailability(Hero hero,IInteractableWithHero obj) {
            return Interactable && !hero.IsPortaling && !AIUtils.IsInCombat(hero)
                ? ActionAvailability.Available : ActionAvailability.Disabled;
        }
        public bool StartInteraction(Hero hero,IInteractableWithHero obj) {
            if (GetAvailability(hero,obj)!=ActionAvailability.Available) return false;
            activate(hero); return true;
        }
        public void FinishInteraction(Hero hero,IInteractableWithHero obj) {}
        public void EndInteraction(Hero hero,IInteractableWithHero obj) {}
        public void DestroyInteraction() {}
    }
}
