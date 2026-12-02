using Awaken.TG.Main.Locations;
using UnityEngine;

namespace GiantNestLodge {
    internal sealed class LocationPose {
        readonly Location model;
        internal readonly Transform host,control;
        internal int commits;
        Vector3 observedPosition,observedScale;
        Quaternion observedRotation;

        internal LocationPose(Location location,Transform visual,Transform editorParent,string role) {
            model=location;
            var candidate=location.MainView==null ? null : location.MainView.transform;
            host=candidate && (visual==candidate || visual.IsChildOf(candidate)) ? candidate : visual;
            // Only this empty sibling is polled for editor input. Its parent is in the
            // editor scene and outside the native ViewParent/visual hierarchy.
            control=new GameObject("Edit pose - "+role).transform;
            control.SetParent(editorParent,false);
            ObserveHost();
        }
        void ObserveHost() {
            control.SetPositionAndRotation(host.position,host.rotation);
            control.localScale=host.localScale;
            observedPosition=control.localPosition; observedRotation=control.localRotation;
            observedScale=control.localScale;
        }
        internal void Sync() {
            if(!host || !control || model.HasBeenDiscarded) return;
            if(!observedPosition.Equals(control.localPosition) || !observedRotation.Equals(control.localRotation) ||
                !observedScale.Equals(control.localScale)) {
                Apply(control.position,control.rotation,control.localScale);
            }
        }
        internal void Apply(Vector3 target,Quaternion rotation,Vector3 scale) {
            if(!host || model.HasBeenDiscarded) return;
            // The native setters move ViewParent in world space. Keep the current
            // model-to-host pivot, including any intervening authored transforms.
            host.localScale=scale;
            if((target-host.position).sqrMagnitude>1e-10f || Quaternion.Angle(rotation,host.rotation)>.001f) {
                Quaternion turn=rotation*Quaternion.Inverse(host.rotation);
                var pivot=model.ViewParent;
                var origin=pivot ? pivot.position : model.Coords;
                var basis=pivot ? pivot.rotation : model.Rotation;
                Vector3 destination=target+turn*(origin-host.position);
                commits++;
                model.MoveAndRotateTo(destination,turn*basis,true);
                // Detached views do not inherit that native write. Correct the host
                // only during this explicit edit, after the location notification.
                if((host.position-target).sqrMagnitude>1e-10f || Quaternion.Angle(host.rotation,rotation)>.001f)
                    host.SetPositionAndRotation(target,rotation);
                Physics.SyncTransforms();
            }
            ObserveHost();
        }
    }
}
