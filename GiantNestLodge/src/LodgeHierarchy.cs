using System;
using System.Collections.Generic;
using UnityEngine;

namespace GiantNestLodge {
    public sealed partial class LodgeEditor {
        internal IEnumerable<Transform> FunctionalHosts() {
            foreach(var p in locations) if(p.host && p.host.gameObject.activeInHierarchy) yield return p.host;
        }
        internal static string GroupName(string value) {
            value=(value??"").Trim();
            if(value.Length>64) value=value.Substring(0,64);
            return value.Length==0 ? "Decoration group" : value;
        }
        internal IEnumerable<string> VisualChildren(string id) {
            Entry e,child;
            if(!entries.TryGetValue(id,out e) || !e.t) yield break;
            foreach(Transform t in e.t) if(objects.TryGetValue(t,out child) && !(child.root && IsGroup(id))) yield return child.id;
            List<Entry> moved;
            if(detached.TryGetValue(e.t,out moved)) foreach(var part in moved) if(part.t) yield return part.id;
        }
        internal bool CanToggleVisual(GameObject obj) {
            Entry e;
            if(!obj || !objects.TryGetValue(obj.transform,out e)) return false;
            if(e.owner=="prop/a14276bc84b459e4ba05d09e73cf24ab") return false;
            if(e.owner.StartsWith("shell/") && e.asset==null) return false;
            if(e.owner.StartsWith("location/") && (e.root || obj.GetComponentInChildren<Awaken.TG.Main.Heroes.Interactions.InteractionObject>(true))) return false;
            foreach(var use in obj.GetComponentsInChildren<LodgeUse>(true)) if(!use.hideWithProp) return false;
            return obj.GetComponentInChildren<Renderer>(true) || obj.GetComponentInChildren<Awaken.ECS.DrakeRenderer.Authoring.DrakeMeshRenderer>(true);
        }
        internal void ToggleVisual(GameObject obj,bool value) {
            if(!CanToggleVisual(obj)) return;
            Checkpoint(); obj.SetActive(value);
            var id=objects[obj.transform].id;
            activeOverrides[id]=value;hiddenRemoved.Remove(id);
        }
        internal string ParentGroup(string id) {
            Entry e,p;
            if(id!=null && entries.TryGetValue(id,out e) && e.t && e.t.parent && objects.TryGetValue(e.t.parent,out p) && IsGroup(p.id)) return p.id;
            return null;
        }
        internal List<string> Placed() {
            var result=new List<string>();
            foreach(var e in roots) if(e.t) result.Add(e.id);
            result.Sort(delegate(string a,string b){int k=string.Compare(Label(a),Label(b),StringComparison.OrdinalIgnoreCase);return k==0 ? string.CompareOrdinal(a,b) : k;});
            return result;
        }
        internal string Label(string id) {
            Entry e; if(!entries.TryGetValue(id,out e) || !e.t) return id;
            if(id=="location/table") return "Dining table";
            if(id=="location/chair") return "Dining chair";
            if(e.root && id.StartsWith("location/")) return id.Substring(9);
            return e.t.name.Replace("(Clone)","").Replace("Housing_Visual_","").Replace("Prefab_","").Replace("_"," ");
        }
        internal bool MatchesVisual(string id,string query) {
            if((Label(id)+" "+id).IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0) return true;
            Entry e;
            if(!entries.TryGetValue(id,out e) || !e.t) return false;
            var f=e.t.GetComponent<MeshFilter>();
            if(f && f.sharedMesh && f.sharedMesh.name.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0) return true;
            var d=e.t.GetComponent<Awaken.ECS.DrakeRenderer.Authoring.DrakeMeshRenderer>();
            if(!d || d.MeshReference==null) return false;
            var row=NativeLibrary.Record(d.MeshReference.AssetGUID);
            return row!=null && row.name.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0;
        }
        internal string Kind(string id) {
            if(IsGroup(id)) return "Groups";
            if(id.StartsWith("location/")) return "Functional furniture";
            if(id.StartsWith("shell/")) return "Architecture";
            var src=entries[id].asset;
            if(id.StartsWith("add/") && src!=null && src.StartsWith(MeshDesign.Prefix)) return "Placed meshes";
            return id.StartsWith("add/") ? "Added decorations" : "Existing furniture";
        }
        internal bool CanDuplicate(string id) {
            Entry e; return id!=null && entries.TryGetValue(id,out e) && e.t &&
                (e.added || sources.ContainsKey(e.t) || (e.asset!=null && meshes.ContainsKey(e.asset)) || CanCopyAttic(e.t.gameObject));
        }
        internal void RenameGroup(string id,string name) {
            if(!IsGroup(id)) throw new ArgumentException("Select a group.");
            Checkpoint(); entries[id].t.name=GroupName(name);
        }
        internal bool CanGroup(string id) {
            Entry e;
            return entries.TryGetValue(id,out e) && e.t && (e.added || (id.StartsWith("mesh/") && e.t.childCount==0 && meshes.ContainsKey(e.asset)));
        }
        internal void GroupBatch(List<string> ids,string destination,string name,bool create) {
            var targets=new List<Transform>();
            var dest=destination==null ? transform : IsGroup(destination) ? entries[destination].t : null;
            if(!dest) throw new ArgumentException("Select a destination group.");
            foreach(string id in ids) {
                Entry e;
                if(!entries.TryGetValue(id,out e) || !e.t || !CanGroup(id)) throw new ArgumentException("Group user-added placements. Native locations and built-in pieces keep their original parents.");
                if(e.t==dest || dest.IsChildOf(e.t)) throw new ArgumentException("A group cannot contain itself or its ancestor.");
                targets.Add(e.t);
            }
            if(targets.Count==0 && !create) return;
            // Reparent only outer selections. Non-uniformly scaled parents can introduce shear.
            targets.RemoveAll(delegate(Transform t){foreach(var other in ids) if(t!=entries[other].t && t.IsChildOf(entries[other].t)) return true;return false;});
            foreach(var t in targets) if(!Uniform(t.parent.lossyScale) || !Uniform(dest.lossyScale)) throw new ArgumentException("Restore uniform group scaling before changing membership.");
            if(create) {
                NewGroup(); Index(); ApplyWaiting(); dest=Selected.transform; dest.name=GroupName(name);
                if(targets.Count>0) dest.position=targets[0].position;
            } else Checkpoint();
            foreach(var t in targets) t.SetParent(dest,true);
            Physics.SyncTransforms(); Report("Moved "+targets.Count+" placements to "+dest.name);
        }
        static bool Uniform(Vector3 s) {return Mathf.Approximately(s.x,s.y) && Mathf.Approximately(s.x,s.z);}
        internal string[] FailedAdditions() {
            var ids=new List<string>(); foreach(var n in failed.Values) if(n.added && !entries.ContainsKey(n.id)) ids.Add(n.id);
            return ids.ToArray();
        }
        internal string[] SlotNames(GameObject target) {
            var d=target.GetComponent<LodgeDrakeSlots>(); if(d && d.keys!=null) {
                var names=new string[d.keys.Length];
                for(int i=0;i<names.Length;i++) { var rec=NativeLibrary.Record(d.keys[i]??""); names[i]=rec==null ? d.keys[i] : rec.name; }
                return names;
            }
            var r=target.GetComponent<Renderer>(); return r ? Array.ConvertAll(r.sharedMaterials,m=>m ? m.name : "(empty)") : new string[0];
        }
        internal void ResetSlots(GameObject obj,int index) {
            Entry e;
            if(!objects.TryGetValue(obj.transform,out e) || e.original==null) throw new ArgumentException("Select an indexed renderer.");
            var d=obj.GetComponent<LodgeDrakeSlots>(); var r=obj.GetComponent<Renderer>();
            Checkpoint();
            if(d && d.keys!=null) {
                var keys=(string[])d.keys.Clone();
                for(int i=0;i<keys.Length;i++) if(index<0 || i==index) keys[i]=d.authored[i];
                d.Assign(keys);
            } else if(r && e.originals!=null && e.originals.Length==r.sharedMaterials.Length) {
                var defaults=(Material[])e.originals.Clone();
                MeshDesign recipe=null;
                if(e.root && e.asset!=null && e.asset.StartsWith(MeshDesign.Prefix)) recipe=MeshDesign.Decode(e.asset);
                if(recipe==null || recipe.sourceFinishes==null) {
                    var current=r.sharedMaterials;
                    for(int i=0;i<current.Length;i++) if(index<0 || i==index) current[i]=defaults[i];
                    r.sharedMaterials=current; assignedMaterials.Remove(e.id); return;
                }
                // Resolve every requested slot before committing the edit.
                int pending=index<0 ? defaults.Length : 1; bool failedReset=false;
                Action complete=delegate {
                    if(--pending!=0 || failedReset || !this || !r) return;
                    var current=r.sharedMaterials;
                    if(current.Length!=defaults.Length) return;
                    for(int i=0;i<current.Length;i++) if(index<0 || index==i) current[i]=defaults[i];
                    r.sharedMaterials=current;assignedMaterials.Remove(e.id);Report("Restored finish on "+obj.name);
                };
                for(int i=0;i<defaults.Length;i++) if(index<0 || index==i) {
                    int slot=i; string key=recipe.sourceFinishes[i];
                    if(key==null || key==recipe.finishes[i]) {complete();continue;}
                    var rec=NativeLibrary.Record(key);
                    art.Get<Material>(key,rec==null ? key : rec.name,delegate(Material m){defaults[slot]=m;complete();},
                        delegate(string why){failedReset=true;Report(why,Outcome.Unavailable);});
                }
            } else throw new ArgumentException("Original slot assignments are unavailable.");
        }
    }

    public sealed partial class LodgePanel {
        string selectedNode="",treeQuery="",groupText="Decoration group",selectionOwner,placementMat="",matLookup="";
        int lastEditorVersion=-1;
        readonly Dictionary<string,int> labelCounts=new Dictionary<string,int>();
        int slotIndex,matPage;
        bool details;
        readonly HashSet<string> folded=new HashSet<string>(),marked=new HashSet<string>();
        readonly HashSet<string> openCategories=new HashSet<string>{"Groups","Functional furniture","Existing furniture","Added decorations","Placed meshes"};
        readonly HashSet<string> openParts=new HashSet<string>();
        Vector2 treeScroll;
        readonly Dictionary<string,bool> searchExpansion=new Dictionary<string,bool>();
        bool IsExpanded(string id,bool normal,bool revealMatch) {
            bool open;
            if(treeQuery.Trim().Length==0) return normal;
            return searchExpansion.TryGetValue(id,out open) ? open : normal || revealMatch;
        }
        void ToggleBranch(string id,bool group,bool open) {
            if(treeQuery.Trim().Length!=0) searchExpansion[id]=!open;
            else if(group) {if(open) folded.Add(id);else folded.Remove(id);}
            else {if(open) openParts.Remove(id);else openParts.Add(id);}
            throw new RefreshWindow();
        }
        void ChildRows(LodgeEditor ed,string parent,int depth,bool filter) {
            foreach(var id in ed.VisualChildren(parent)) {
                bool direct=filter && ed.MatchesVisual(id,treeQuery.Trim());
                if(filter && !direct && !MatchesBranch(ed,null,id)) continue;
                bool expand=IsExpanded(id,openParts.Contains(id),filter && !direct);
                bool any=false;
                using(new GUILayout.HorizontalScope()) {
                    GUILayout.Space(Math.Min(depth,6)*10);
                    foreach(var child in ed.VisualChildren(id)) {any=true;break;}
                    if(any && ActionButton(expand ? "−" : "+",GUILayout.Width(26))) ToggleBranch(id,false,expand);
                    if(ActionButton((id==selectedNode ? "› " : "")+ed.Label(id))) SetTarget(ed.FindPiece(id));
                }
                if(any && expand) ChildRows(ed,id,depth+1,filter && !direct);
            }
        }
        GameObject slotOwner;
        void PreviewFinish(GameObject obj,int slot,string guid) {
            if(preview) Destroy(preview);
            int token=++epoch; var site=shown;
            var filter=obj.GetComponent<MeshFilter>();
            var drake=obj.GetComponent<Awaken.ECS.DrakeRenderer.Authoring.DrakeMeshRenderer>();
            Action<Mesh> show=delegate(Mesh mesh) {
                if(!this || token!=epoch || !mesh || !obj || shown!=site || !LodgeInput.ExplorerOpen()) return;
                var row=NativeLibrary.Record(guid);
                site.art.Get<Material>(guid,row==null ? guid : row.name,delegate(Material finish) {
                    if(!this || token!=epoch || !obj || !mesh || shown!=site || !LodgeInput.ExplorerOpen()) return;
                    var ghost=new GameObject("Material preview · "+obj.name);preview=ghost;
                    UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(ghost,site.Scene);
                    ghost.AddComponent<MeshFilter>().sharedMesh=mesh;
                    var surface=ghost.AddComponent<MeshRenderer>();
                    var r=obj.GetComponent<MeshRenderer>();
                    var mats=r ? r.sharedMaterials : new Material[mesh.subMeshCount];
                    if(slot>=mats.Length) {Destroy(ghost);return;}
                    mats[slot]=finish;surface.sharedMaterials=mats;
                    var binding=obj.GetComponent<LodgeDrakeSlots>();
                    if(binding && binding.keys!=null) for(int i=0;i<Math.Min(mats.Length,binding.keys.Length);i++) {
                        int other=i;if(i==slot) continue;
                        site.Models.Try<Material>(binding.keys[i],delegate(Material m){if(m && surface && preview==ghost) {mats[other]=m;surface.sharedMaterials=mats;}});
                    }
                    FitPreview(ghost);message="Preview copy · "+obj.name+" · slot "+slot+". Apply to change the placement.";
                },delegate(string why){if(this && epoch==token) SetMessage(why,Outcome.Unavailable);});
            };
            if(filter && filter.sharedMesh) show(filter.sharedMesh);
            else if(drake && drake.MeshReference!=null) site.Models.Try<Mesh>(Convert.ToString(drake.MeshReference.RuntimeKey),delegate(Mesh m){
                if(m) show(m);else if(this && epoch==token) SetMessage("Preview geometry unavailable.",Outcome.Unavailable);
            });
            else SetMessage("Preview geometry unavailable on this surface.",Outcome.Unavailable);
        }
        void SetTarget(GameObject obj) {
            if(picked!=obj) { if(preview && tab==0) {epoch++;Destroy(preview);} slotIndex=0; slotOwner=null; placementMat=""; picker=""; message=""; }
            picked=obj;
            if(shown.Editor && obj) {
                var id=shown.Editor.IdOf(obj); selectedNode=id;
                if(id.Length>0) { shown.Editor.Select(id); selectionOwner=shown.Editor.SelectedId;
                    openCategories.Add(shown.Editor.Kind(selectionOwner));
                    for(var g=shown.Editor.ParentGroup(selectionOwner);g!=null;g=shown.Editor.ParentGroup(g)) folded.Remove(g);
                }
            }
            if(obj) {
                var f=shown.Finishes.Faces.Find(x=>x.r && x.r.gameObject==obj);
                if(f!=null && (piece!=f.id || group!=f.group)) {shown.Finishes.Cancel();group=f.group;piece=f.id;uvTarget=null;}
            }
        }
        void Hierarchy(LodgeEditor ed) {
            var ids=ed.Placed(); labelCounts.Clear();
            marked.RemoveWhere(k=>!ids.Contains(k));
            foreach(var id in ids) {string label=ed.Label(id); int n;labelCounts.TryGetValue(label,out n);labelCounts[label]=n+1;}
            using(new GUILayout.HorizontalScope()) { GUILayout.Label("Search",GUILayout.Width(54)); string queryText=GUILayout.TextField(treeQuery); if(queryText!=treeQuery) {treeQuery=queryText;searchExpansion.Clear();treeScroll=Vector2.zero;} }
            using(var scroll=new GUILayout.ScrollViewScope(treeScroll,GUILayout.Height(175))) {
                treeScroll=scroll.scrollPosition;
                foreach(string section in new[]{"Groups","Functional furniture","Existing furniture","Added decorations","Placed meshes","Architecture"}) {
                    bool searching=treeQuery.Trim().Length>0;
                    if(!searching) {
                        if(ActionButton((openCategories.Contains(section) ? "− " : "+ ")+section)) {
                            if(!openCategories.Remove(section)) openCategories.Add(section);
                        }
                        if(!openCategories.Contains(section)) continue;
                    }
                    foreach(var id in ids) if(ed.Kind(id)==section && ed.ParentGroup(id)==null)
                        TreeRow(ed,ids,id,0,searching);
                }
            }
            if(!picked && ed.Selected) SetTarget(ed.Selected);
            if(picked) ObjectInspector(ed,ids);
            else GUILayout.Label("Pick a surface or choose a row to inspect.");
            using(new GUILayout.HorizontalScope()) {
                groupText=GUILayout.TextField(groupText,64);
                if(ActionButton(marked.Count>0 ? "Group marked ("+marked.Count+")" : "Create group")) {
                    ed.GroupBatch(new List<string>(marked),null,groupText,true); marked.Clear();SetTarget(ed.Selected);
                }
            }
        }
        bool MatchesBranch(LodgeEditor ed,List<string> ids,string id) {
            if(ed.MatchesVisual(id,treeQuery.Trim())) return true;
            foreach(string child in ed.VisualChildren(id)) if(MatchesBranch(ed,ids,child)) return true;
            if(ids!=null && ed.IsGroup(id)) foreach(string child in ids) if(ed.ParentGroup(child)==id && MatchesBranch(ed,ids,child)) return true;
            return false;
        }
        void TreeRow(LodgeEditor ed,List<string> ids,string id,int depth,bool searching) {
            string parent=ed.ParentGroup(id),label=ed.Label(id);
            bool direct=searching && ed.MatchesVisual(id,treeQuery.Trim());
            if(searching && !direct && !MatchesBranch(ed,ids,id)) return;
            var members=ed.IsGroup(id) ? ids.FindAll(k=>ed.ParentGroup(k)==id) : null;
            bool expand=IsExpanded(id,members==null ? openParts.Contains(id) : !folded.Contains(id),searching && !direct);
            using(new GUILayout.HorizontalScope()) {
                if(depth>0) GUILayout.Space(Math.Min(depth,6)*10);
                if(ed.CanGroup(id)) {
                    bool mark=GUILayout.Toggle(marked.Contains(id),"",GUILayout.Width(20));
                    if(mark) marked.Add(id); else marked.Remove(id);
                }
                if(members!=null && ActionButton(expand ? "−" : "+",GUILayout.Width(28))) ToggleBranch(id,true,expand);
                if(members==null) {
                    bool any=false;foreach(var child in ed.VisualChildren(id)) {any=true;break;}
                    if(any && ActionButton(expand ? "−" : "+",GUILayout.Width(26))) ToggleBranch(id,false,expand);
                }
                bool duplicate=labelCounts[label]>1;
                if(duplicate) label+=" · "+(id.StartsWith("add/") ? id.Substring(4,6) : id.Substring(id.LastIndexOf('/')+1));
                if(searching && parent!=null) label+="  /  "+ed.Label(parent);
                if(ActionButton((id==ed.SelectedId ? "▶ " : "")+label+(members==null ? "" : " ("+members.Count+")"))) SetTarget(ed.FindPiece(id));
            }
            if(!expand) return;
            if(members==null) ChildRows(ed,id,depth+1,searching && !direct);
            else foreach(var k in members) TreeRow(ed,ids,k,depth+1,searching && !direct);
        }
        void ObjectInspector(LodgeEditor ed,List<string> ids) {
            string id=ed.SelectedId;
            if(id==null || !ids.Contains(id)) return;
            GUILayout.Label(ed.Label(id)+"  ·  "+ed.Kind(id));
            var root=ed.Selected;
            if(picked!=root) {
                GUILayout.Label("Component · "+picked.name);
                if(ActionButton("Select placement root")) SetTarget(root);
            }
            string parent=ed.ParentGroup(id);
            if(parent!=null && ActionButton("Parent group · "+ed.Label(parent))) SetTarget(ed.FindPiece(parent));
            if(ed.SelectedId!=id) return;
            if(ed.CanToggleVisual(picked)) {
                bool active=GUILayout.Toggle(picked.activeSelf,"Active · "+picked.name);
                if(active!=picked.activeSelf) ed.ToggleVisual(picked,active);
            }
            PoseControls(picked);
            AdvancedInspection(picked);
            if(picked==root) {
                var collision=root.GetComponent<LodgeCollision>();
                if(collision) {
                    GUILayout.Label("Collision · "+collision.Status);
                    bool solid=GUILayout.Toggle(collision.Solid,"Solid during gameplay");
                    if(solid!=collision.Solid) {ed.Checkpoint();collision.SetSolid(solid);}
                }
                if(ed.CanDuplicate(id)) {
                    if(ActionButton("Duplicate "+ed.Label(id))) {ed.DuplicateDecoration(root); marked.Clear();}
                    if(!ed.CanCopyAttic(root) && ActionButton("Remove "+ed.Label(id))) {ed.DeleteDecoration(id); marked.Remove(id);picked=null;return;}
                } else if(id.StartsWith("location/")) GUILayout.Label("Native location · retains its gameplay parent and inventory. Duplicate and group unavailable.");
                if(ed.IsGroup(id)) {
                    if(ActionButton("Rename group using name field below")) ed.RenameGroup(id,groupText);
                    var children=ids.FindAll(k=>ed.ParentGroup(k)==id);
                    if(children.Count>0 && ActionButton("Release all "+children.Count+" members to room")) ed.GroupBatch(children,null,null,false);
                }
                if(ed.CanGroup(id)) {
                    var groups=ids.FindAll(k=>ed.IsGroup(k) && k!=id);
                    var labels=groups.ConvertAll(k=>ed.Label(k)+" · "+k.Substring(4,6));
                    var choice=Pick("Move to group",marked.Count>0 ? marked.Count+" marked placements" : ed.Label(id),labels);
                    if(choice!=null) {ed.GroupBatch(marked.Count>0 ? new List<string>(marked) : new List<string>{id},groups[labels.IndexOf(choice)],null,false);marked.Clear();}
                    if(parent!=null && ActionButton("Release this placement")) ed.GroupBatch(new List<string>{id},null,null,false);
                }
            }
            if(!picked) return;
            if(!ed.IsGroup(id)) SurfaceInspector(ed,picked);
            details=GUILayout.Toggle(details,"Technical details");
            if(details) GUILayout.Label(ed.IdOf(picked));
        }
        void SurfaceInspector(LodgeEditor ed,GameObject target) {
            // A registered placement can wrap several independent renderer nodes.
            var surfaces=new List<GameObject>();
            foreach(var r in target.GetComponentsInChildren<Renderer>(true)) if(r is MeshRenderer || r is SkinnedMeshRenderer) surfaces.Add(r.gameObject);
            foreach(var d in target.GetComponentsInChildren<LodgeDrakeSlots>(true)) if(!surfaces.Contains(d.gameObject)) surfaces.Add(d.gameObject);
            if(surfaces.Count==0) return;
            if(!slotOwner || !surfaces.Contains(slotOwner)) {slotOwner=surfaces[0];slotIndex=0;}
            if(surfaces.Count>1) {
                var names=new List<string>(); for(int i=0;i<surfaces.Count;i++) names.Add((i+1)+" · "+surfaces[i].name);
                var next=Pick("Surface",names[surfaces.IndexOf(slotOwner)],names);
                if(next!=null) {slotOwner=surfaces[names.IndexOf(next)];slotIndex=0;placementMat="";}
            }
            string[] slots=ed.SlotNames(slotOwner); if(slots.Length==0) return;
            slotIndex=Mathf.Clamp(slotIndex,0,slots.Length-1);
            for(int i=0;i<slots.Length;i++) if(ActionButton((i==slotIndex ? "▶ " : "")+"Slot "+i+" · "+slots[i])) {slotIndex=i;placementMat="";}
            MaterialChoice(ref placementMat,"Replacement",null);
            if(placementMat.Length>0 && ActionButton("Preview slot "+slotIndex+" on a copy")) PreviewFinish(slotOwner,slotIndex,placementMat);
            if(preview && ActionButton("Dismiss preview")) {epoch++;Destroy(preview);}
            if(placementMat.Length>0 && ActionButton("Apply to "+slotOwner.name+" · slot "+slotIndex)) {
                epoch++; if(preview) Destroy(preview); var id=ed.IdOf(slotOwner);
                if(slotOwner.GetComponent<LodgeDrakeSlots>()) ed.SetDrakeMaterial(id,slotIndex,placementMat);
                else ed.SetMaterial(id,slotIndex,placementMat);
            }
            if(ActionButton("Restore original slot "+slotIndex)) ed.ResetSlots(slotOwner,slotIndex);
            if(slots.Length>1 && ActionButton("Restore all slots on "+slotOwner.name)) ed.ResetSlots(slotOwner,-1);
        }
        string lastMatSearch;
        List<NativeRecord> materialMatches;
        void MaterialChoice(ref string key,string context,string native) {
            var selected=NativeLibrary.Record(key??"");
            if(ActionButton(context+" · "+(selected!=null ? selected.name : native??"Choose material"))) {
                picker=picker==context ? "" : context; matLookup=""; matPage=0; throw new RefreshWindow();
            }
            if(picker!=context) return;
            string q=GUILayout.TextField(matLookup); if(q!=matLookup) {matLookup=q;matPage=0;}
            if(materialMatches==null || lastMatSearch!=q) {lastMatSearch=q; materialMatches=NativeLibrary.Rows.FindAll(r=>r.kind=="Material" && (r.name.IndexOf(q,StringComparison.OrdinalIgnoreCase)>=0 || r.guid.StartsWith(q,StringComparison.OrdinalIgnoreCase)));}
            var options=materialMatches; Page(ref matPage,options.Count,5);
            for(int i=matPage*5;i<Math.Min(options.Count,matPage*5+5);i++) if(ActionButton(options[i].Label)) {key=options[i].guid;picker="";message="";}
            if(ActionButton("Clear choice")) {key="";picker="";}
        }
    }
}
