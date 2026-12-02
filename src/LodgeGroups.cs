using System;
using System.Collections.Generic;
using UnityEngine;

namespace GiantNestLodge {
    public sealed partial class LodgeEditor {
        internal const string GroupSource="assembly09/group";
        internal const string AtticSource="assembly09/attic-window";
        internal const string GroundSource="assembly092/ground-window";
        static bool GroundWindow(Transform t) { return t.name=="Ground Window West" || t.name=="Ground Window East"; }
        static string AsBuiltRecipe(Transform t) { return GroundWindow(t) ? GroundSource : AtticSource; }
        public void NewGroup() { PlaceNew(GroupSource); }
        internal bool IsGroup(string id) {
            Entry e; return id!=null && entries.TryGetValue(id,out e) && e.t && e.asset==GroupSource;
        }
        void DetachPlacedChildren(Transform group) {
            if(!group) return;
            foreach(var e in roots) if(e.t && e.t.parent==group) e.t.SetParent(transform,true);
        }
        // Copies registered placement roots, preserving source references and child overrides.
        void CopyAssembly(Entry owner) {
            Checkpoint();
            var remap=new Dictionary<string,string>();
            foreach(var e in roots) if(e.t && (e==owner || e.t.IsChildOf(owner.t))) {
                if(e!=owner && !CanGroup(e.id)) throw new InvalidOperationException("Only group added decorations.");
                remap[e.id]="add/"+Guid.NewGuid().ToString("N");
            }
            var nodes=new List<LayoutNode>();
            foreach(var e in entries.Values) {
                string newOwner;
                if(!e.t || !remap.TryGetValue(e.owner,out newOwner)) continue;
                var n=Read(e);
                Lamp edited; n.light=lightEdits.TryGetValue(e.id,out edited) ? edited : e.original.light;
                n.changes=n.Difference(e.original);
                if(e.root) {
                    if(n.solid.HasValue) n.changes|=LayoutNode.Collision;
                    n.added=true; n.changes|=LayoutNode.Size|LayoutNode.Pose|LayoutNode.Active;
                    if(e==owner) {
                        n.parent="@room"; n.pos=transform.InverseTransformPoint(e.t.position);
                        n.rot=Quaternion.Inverse(transform.rotation)*e.t.rotation; n.scale=e.t.lossyScale;
                        n.pos+=DuplicateOffset(n.pos);
                        if(n.asset==null) n.asset=AsBuiltRecipe(e.t);
                    } else n.changes|=LayoutNode.Parent;

                } else if(n.changes==0) continue;
                n.id=newOwner+e.id.Substring(e.owner.Length);
                if(n.parent!="@room") {
                    Entry parent;
                    if(!entries.TryGetValue(n.parent,out parent) || !remap.ContainsKey(parent.owner))
                        throw new InvalidOperationException("Assembly has an external child parent.");
                    n.parent=remap[parent.owner]+parent.id.Substring(parent.owner.Length);
                }
                // Built-in and duplicated attic children have a different owning source id.
                if(owner.asset==null && e.owner==owner.id) n.asset=AsBuiltRecipe(owner.t);
                nodes.Add(n);
            }
            foreach(var n in nodes) {waiting[n.id]=n;if(n.added) drafts.Add(n.id);}
            SelectedId=remap[owner.id]; ApplyWaiting(); Report("Copied assembly "+SelectedId);
        }
        internal bool CanCopyAttic(GameObject obj) {
            var builder=LodgePlugin.Instance.VisibleSite;
            return builder!=null && builder.Editor==this && obj && obj.transform.parent==transform && (obj.transform==builder.AtticAssembly || GroundWindow(obj.transform));
        }
        internal void MakeAtticCopy(LayoutNode n) {
            // Use the immutable as-built geometry. Individual material and pose changes are
            // applied afterwards by the same hierarchy delta loader as the original.
            var finishes=GetComponent<LodgeFinishes>();
            var original=transform.Find(n.asset==GroundSource ? "Ground Window West" : "Attic Window Interior");
            if(!original) return;
            foreach(Transform child in original) {
                var f=finishes.Faces.Find(delegate(LodgeFinishes.Face face){return face.r && face.r.transform==child;});
                if(f==null || !f.mesh || !f.authored) { constructing.Remove(n.id); return; }
            }
            var obj=new GameObject(n.asset==GroundSource ? "Added ground window" : "Added attic window"); obj.transform.SetParent(transform,false);
            foreach(Transform child in original) {
                var f=finishes.Faces.Find(delegate(LodgeFinishes.Face face){return face.r && face.r.transform==child;});
                var piece=new GameObject(child.name); piece.transform.SetParent(obj.transform,false);
                piece.transform.localPosition=f.pos; piece.transform.localRotation=f.rot; piece.transform.localScale=f.scale;
                var mesh=Instantiate(f.mesh); mesh.uv=f.authoredUV;
                piece.AddComponent<MeshFilter>().sharedMesh=mesh; piece.AddComponent<LodgeMeshOwner>().owned=mesh;
                piece.AddComponent<MeshRenderer>().sharedMaterial=f.authored;
                finishes.RegisterAddition(piece,f.authored,mesh);
            }
            FinishAddition(obj,n);
        }
    }
}
