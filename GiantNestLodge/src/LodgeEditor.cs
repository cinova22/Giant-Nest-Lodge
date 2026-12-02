using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Awaken.TG.Main.Locations;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace GiantNestLodge {
    // This component is the command surface in UnityExplorer. It lives outside every editable item.
    public sealed partial class LodgeEditor : MonoBehaviour {
        internal static LodgeEditor Current;
        sealed class Entry {
            internal string id,asset,owner;
            internal Transform t,initialParent;
            internal LayoutNode original;
            internal Material[] originals;
            internal bool added,root,wick;
        }
        readonly Dictionary<string,Entry> entries=new Dictionary<string,Entry>(StringComparer.Ordinal);
        readonly Dictionary<Transform,Entry> objects=new Dictionary<Transform,Entry>();
        readonly List<Entry> roots=new List<Entry>();
        readonly List<LocationPose> locations=new List<LocationPose>();
        readonly Stack<LayoutFile> undo=new Stack<LayoutFile>(),redo=new Stack<LayoutFile>();
        readonly Dictionary<string,LayoutNode> waiting=new Dictionary<string,LayoutNode>();
        readonly Dictionary<string,LayoutNode> failed=new Dictionary<string,LayoutNode>();
        readonly HashSet<string> constructing=new HashSet<string>();
        readonly HashSet<string> hiddenRemoved=new HashSet<string>();
        readonly HashSet<string> stamps=new HashSet<string>();
        NativeArt art;
        Transform tools;
        float nextScan;
        readonly HashSet<string> awaitRebuild=new HashSet<string>();
        bool shell,activeDamaged;
        int generation;
        internal Outcome StatusKind {get;private set;}
        internal int StatusVersion {get;private set;}
        public string Status { get; private set; }
        public static LodgeEditor Session { get { return Current; } }
        public string LayoutDirectory { get { return LayoutStore.DirectoryPath; } }
        internal NativeModels Models;
        internal void Initialize(NativeArt assets) {
            Current=this; art=assets;
            foreach(var item in LodgeAsset.Catalog) {
                if(item.material==null) prefabNames[item.guid]=item.name;
                else meshes[item.guid]=new MeshRecipe{name=item.name,materialGuid=item.material,materialName=item.materialName};
            }
            var handles=new GameObject("Lodge decoration stamps - Instantiate a child");
            SceneManager.MoveGameObjectToScene(handles,gameObject.scene); tools=handles.transform;
            try {
                LayoutStore.EnsureTested();
                TestWindowMigration();
                TestStashMigration();
                Queue(File.Exists(LayoutStore.Active) ? LayoutStore.Read(LayoutStore.Active) : LayoutStore.FurnishedDefault());
            } catch(LayoutStore.MissingNodes ex) { Report(ex.Message+" Using defaults. Next validated export will archive this header.",Outcome.Warning); }
            catch(Exception ex) {
                activeDamaged=true; Report("Layout initialization failed. Files preserved: "+ex.Message,Outcome.Error);
                LodgePlugin.Log.LogError(ex);
            }
        }
        void OnDestroy() { if(Current==this) Current=null; if(tools) Destroy(tools.gameObject); }
        internal static bool IsGuid(string value) { Guid g; return value!=null && Guid.TryParseExact(value,"N",out g); }
        internal void Notify(string message) { Report(message); }
        void Report(string message,Outcome outcome=Outcome.Info) {
            Status=message; StatusKind=outcome; StatusVersion++;
            if(outcome==Outcome.Error) LodgePlugin.Log.LogError(message);
            else if(outcome==Outcome.Warning || outcome==Outcome.Unavailable) LodgePlugin.Log.LogWarning(message);
            else LodgePlugin.Log.LogInfo("Lodge editor: "+message);
        }

        internal void RegisterShell() {
            for(int i=0;i<transform.childCount;i++) {
                var t=transform.GetChild(i);
                Register(t,"shell/"+Segment(t),null,false);
            }
            shell=true;
        }
        internal void RegisterLocation(string role,string guid,Location model,Transform view) {
            var pose=new LocationPose(model,view,tools,role);
            Register(pose.host,"location/"+role,guid,false); locations.Add(pose);
        }
        sealed class MeshRecipe { internal string name,materialGuid,materialName; }
        readonly Dictionary<string,MeshRecipe> meshes=new Dictionary<string,MeshRecipe>();
        internal void RegisterMesh(Transform t,string guid,string name=null,string materialGuid=null,string materialName=null) {
            Register(t,"mesh/"+guid,guid,false);
            if(materialGuid!=null) {
                meshes[guid]=new MeshRecipe{name=name,materialGuid=materialGuid,materialName=materialName};
                Stamp(t,guid);
            }
        }
        readonly Dictionary<string,string> prefabNames=new Dictionary<string,string>();
        internal void RegisterStash(Transform anchor) {
            const string legacy="a14276bc84b459e4ba05d09e73cf24ab";
            Register(anchor,"prop/"+legacy,legacy,false);
        }
        internal void RegisterProp(Transform t,Transform body,GameObject prefab,string guid,bool decorative) {
            Register(t,"prop/"+guid,guid,false);
            prefabNames[guid]=prefab.name;
            string reason;
            if(decorative && (IsDecoration(prefab,out reason) || LodgeAsset.Listed(guid))) {
                sources[t]=body;
                Stamp(body,guid);
            }
        }
        readonly Dictionary<Transform,Transform> sources=new Dictionary<Transform,Transform>();
        readonly Dictionary<string,Lamp> lightEdits=new Dictionary<string,Lamp>();
        public string SelectedId { get; private set; }
        public GameObject Selected { get { Entry e; return SelectedId!=null && entries.TryGetValue(SelectedId,out e) && e.t ? e.t.gameObject : null; } }
        readonly Dictionary<Transform,List<Entry>> detached=new Dictionary<Transform,List<Entry>>();
        void IndexDetached() {
            detached.Clear();
            foreach(var e in entries.Values) {
                if(e.root || !e.t || !e.initialParent || e.t.parent==e.initialParent ||
                    (e.t.parent && objects.ContainsKey(e.t.parent)) || e.initialParent.IsChildOf(e.t) ||
                    e.t.gameObject.scene!=e.initialParent.gameObject.scene) continue;
                List<Entry> siblings;
                if(!detached.TryGetValue(e.initialParent,out siblings)) detached.Add(e.initialParent,siblings=new List<Entry>());
                siblings.Add(e);
            }
        }
        internal IEnumerable<Transform> PickRoots() {
            foreach(var e in roots) if(e.t && !e.t.IsChildOf(transform)) yield return e.t;
            foreach(var list in detached.Values) foreach(var e in list) if(e.t) yield return e.t;
        }
        internal List<string> Decorations() {
            var ids=new List<string>();
            foreach(var e in roots) if(e.t && (e.added || sources.ContainsKey(e.t) || (e.asset!=null && meshes.ContainsKey(e.asset)))) ids.Add(e.id);
            ids.Sort(StringComparer.Ordinal); return ids;
        }
        internal string DecorationLabel(string id) { Entry e; return entries.TryGetValue(id,out e) && e.t ? e.t.name : id; }
        public void Select(string id) {
            if(!FindPiece(id)) throw new ArgumentException("Unknown piece: "+id);
            SelectedId=entries[id].owner;
        }
        public void CaptureLight(GameObject obj) {
            Index(); Entry e;
            if(!obj || !objects.TryGetValue(obj.transform,out e) || !obj.GetComponent<Light>()) throw new ArgumentException("Select an indexed lodge Light.");
            Checkpoint(); lightEdits[e.id]=new Lamp(obj.GetComponent<Light>());
            Report("Captured light "+e.id);
        }
        void Stamp(Transform source,string guid) {
            if(!stamps.Add(guid)) return;
            var g=new GameObject("Instantiate "+source.name);
            g.transform.SetParent(tools,false);
            g.transform.SetPositionAndRotation(source.position,source.rotation);
            g.transform.localScale=source.lossyScale;
            g.AddComponent<LodgeStamp>().Configure(guid);
        }
        readonly Dictionary<string,bool> activeOverrides=new Dictionary<string,bool>();
        internal void AuthoredInactive(GameObject obj) {
            Entry e;
            if(objects.TryGetValue(obj.transform,out e) && e.original!=null) {
                e.original.active=false; bool active;
                if(activeOverrides.TryGetValue(e.id,out active)) { obj.SetActive(active); return; }
            }
            obj.SetActive(false);
        }
        internal void AuthoredMaterial(Renderer r) {
            Entry e;
            if(!r || !objects.TryGetValue(r.transform,out e) || e.original==null) return;
            e.originals=r.sharedMaterials; e.original.materials=Names(e.originals);
            LayoutNode n;
            if(assignedMaterials.TryGetValue(e.id,out n)) {
                var slots=new LayoutNode{id=e.id,asset=e.asset,changes=LayoutNode.Materials,materials=n.materials};
                Apply(e,slots);
            }
        }
        readonly Dictionary<string,LayoutNode> assignedMaterials=new Dictionary<string,LayoutNode>();
        Entry Register(Transform t,string id,string asset,bool added) {
            Entry existing;
            if(entries.TryGetValue(id,out existing)) {
                if(existing.t==t) return existing;
                if(existing.t) throw new InvalidOperationException("Duplicate stable lodge id: "+id);
                ForgetTree(id);
            }
            var e=new Entry{t=t,id=id,asset=asset,owner=id,root=true,added=added,initialParent=t.parent};
            roots.Add(e); entries.Add(id,e); objects.Add(t,e); nextScan=0;
            return e;
        }
        void ForgetTree(string owner) {
            foreach(var e in new List<Entry>(entries.Values)) if(e.owner==owner) {
                if(!ReferenceEquals(e.t,null)) objects.Remove(e.t);
                entries.Remove(e.id); roots.Remove(e); hiddenRemoved.Remove(e.id); assignedMaterials.Remove(e.id);
            }
        }
        static string Segment(Transform t) {
            int ordinal=0;
            if(t.parent) for(int i=0;i<t.GetSiblingIndex();i++) if(t.parent.GetChild(i).name==t.name) ordinal++;
            return Uri.EscapeDataString(t.name)+"["+ordinal+"]";
        }
        void IndexChildren(Entry parent) {
            for(int i=0;i<parent.t.childCount;i++) {
                var child=parent.t.GetChild(i); if(child.GetComponent<LodgePhysicsPart>()) continue;
                var stash=child.GetComponent<StashVisual>();
                if(stash && !stash.ready) continue;
                Entry e;
                if(objects.TryGetValue(child,out e)) { if(!e.root) IndexChildren(e); continue; }
                string id=parent.id+"/"+Segment(child);
                if(entries.ContainsKey(id)) {
                    // Existing siblings retain their IDs when a same-named sibling is removed.
                    int suffix=1; string stem=id;
                    while(entries.ContainsKey(id)) id=stem+"~"+suffix++;
                }
                e=new Entry{t=child,id=id,asset=parent.asset,owner=parent.owner,initialParent=child.parent};
                entries.Add(id,e); objects.Add(child,e); IndexChildren(e);
            }
        }
        void Index() {
            // Construction and native visual callbacks can add room children after RegisterShell.
            // Use only our actual room and registered native hosts, never the whole campaign scene.
            if(shell) foreach(Transform child in transform) {
                if(objects.ContainsKey(child) || child.GetComponent<LodgePhysicsPart>()) continue;
                if(!child.GetComponentInChildren<Renderer>(true) &&
                    !child.GetComponentInChildren<Awaken.ECS.DrakeRenderer.Authoring.DrakeMeshRenderer>(true)) continue;
                Register(child,"visual/"+Segment(child),null,false);
            }
            foreach(var e in roots) if(e.t) IndexChildren(e);
            foreach(var e in entries.Values) if(e.t && e.original==null) {
                var finish=e.t.GetComponent<Renderer>(); if(finish && e.owner.StartsWith("add/")) GetComponent<LodgeFinishes>().ExposeAddition(finish,e.id);
                e.initialParent=e.t.parent; e.original=Read(e);
                var drake=e.t.GetComponent<LodgeDrakeSlots>();
                if(drake && drake.authored!=null) e.original.drake=(string[])drake.authored.Clone();
                var r=e.t.GetComponent<Renderer>(); if(r) e.originals=r.sharedMaterials;
            }
            IndexDetached();
        }
        void LateUpdate() {
            foreach(var loc in locations) loc.Sync();
            if(!shell) return;
            WatchEdits();
            if(Time.unscaledTime<nextScan) return;
            nextScan=Time.unscaledTime+.75f;
            if(waiting.Count!=0 || LodgeInput.ExplorerOpen() || roots.Exists(delegate(Entry e){return e.original==null && e.t;})) {
                Index(); ApplyWaiting();
            }
        }
        string ParentId(Transform t) {
            Entry p;
            return t.parent && objects.TryGetValue(t.parent,out p) ? p.id : "@room";
        }
        string[] Names(Material[] materials) {
            var result=new string[materials.Length];
            for(int i=0;i<result.Length;i++) result[i]=art.MaterialKey(materials[i]);
            return result;
        }
        LayoutNode Read(Entry e) {
            var t=e.t; var r=t.GetComponent<Renderer>(); var l=t.GetComponent<Light>();
            var drake=t.GetComponent<LodgeDrakeSlots>();
            string parent=ParentId(t); bool room=parent=="@room";
            var collision=e.root ? t.GetComponent<LodgeCollision>() : null;
            var native=e.root ? NativePose(t) : null;
            var authored=native!=null ? native.control : t;
            return new LayoutNode{id=e.id,asset=e.asset,solid=collision ? (bool?)collision.Solid : null,groupName=e.root && e.asset==GroupSource ? t.name : null,parent=parent,added=e.added,wick=e.wick,active=t.gameObject.activeSelf,
                pos=room ? transform.InverseTransformPoint(authored.position) : native==null ? t.localPosition : t.parent.InverseTransformPoint(authored.position),
                rot=room ? Quaternion.Inverse(transform.rotation)*authored.rotation : native==null ? t.localRotation : Quaternion.Inverse(t.parent.rotation)*authored.rotation,scale=authored.localScale,
                uv=r ? GetComponent<LodgeFinishes>().ReadUV(r) : null,
                materials=r ? Names(GetComponent<LodgeFinishes>().ForSnapshot(r)) : null,drake=drake && drake.keys!=null ? (string[])drake.keys.Clone() : null,light=l ? new Lamp(l) : null};
        }
        LayoutFile Snapshot() {
            foreach(var loc in locations) loc.Sync();
            Index(); ApplyWaiting();
            var map=new SortedDictionary<string,LayoutNode>(StringComparer.Ordinal);
            foreach(var e in entries.Values) {
                if(!e.t) {
                    if(!awaitRebuild.Contains(e.id) && !e.added && (!e.owner.StartsWith("add/",StringComparison.Ordinal) || (entries.ContainsKey(e.owner) && entries[e.owner].t))) map[e.id]=new LayoutNode{id=e.id,asset=e.asset,changes=LayoutNode.Removed};
                    continue;
                }
                var n=Read(e);
                if(n.drake!=null && e.original.drake==null) e.original.drake=e.t.GetComponent<LodgeDrakeSlots>().authored;
                Lamp edited;
                n.light=lightEdits.TryGetValue(e.id,out edited) ? edited : e.original.light;
                n.changes=n.Difference(e.original);
                if(edited!=null) n.changes|=LayoutNode.Lighting;
                if(e.added) {
                    if(n.solid.HasValue) n.changes|=LayoutNode.Collision;
                    n.changes|=LayoutNode.Pose|LayoutNode.Size|LayoutNode.Active;
                    if(n.parent!="@room") n.changes|=LayoutNode.Parent;
                }
                if(hiddenRemoved.Contains(n.id) && !n.active) n.changes|=LayoutNode.Removed;
                if(n.changes!=0) map[n.id]=n;
            }
            foreach(var pending in new[]{waiting,failed}) foreach(var n in pending.Values) {
                LayoutNode live;
                map[n.id]=map.TryGetValue(n.id,out live) && live.asset==n.asset && (live.changes&LayoutNode.Removed)==0
                    ? n.WithLiveFields(live) : n;
            }
            return new LayoutFile{groundWindowDefaults=1,nodes=new List<LayoutNode>(map.Values)};
        }
        // Promote only the recorded copies or an unambiguous match for the approved pose.
        // Restore/import operate in memory. LayoutStore writes only on explicit export.
        static void MigrateGroundWindows(LayoutFile file) {
            if(file.groundWindowDefaults==1) return;
            foreach(var n in file.nodes) if((n.changes&LayoutNode.Active)!=0 &&
                (n.id.StartsWith("shell/Window%20sill[",StringComparison.Ordinal) || n.id.StartsWith("shell/Casement[",StringComparison.Ordinal) ||
                 n.id.StartsWith("shell/Shutter%20board[",StringComparison.Ordinal) || n.id.StartsWith("shell/Shutter%20strap[",StringComparison.Ordinal) ||
                 n.id=="shell/West%20glazing[0]" || n.id=="shell/East%20glazing[0]")) n.active=false;
            foreach(int sign in new[]{-1,1}) {
                string target="shell/Ground%20Window%20"+(sign<0 ? "West" : "East")+"[0]";
                string known=sign<0 ? "add/89bd25df23ff45598bc0ade18e7f3c23" : "add/b7f1d49850e24f759cffa453b7a20708";
                if(file.nodes.Exists(n=>n.id==target || n.id.StartsWith(target+"/",StringComparison.Ordinal))) continue;
                var original=file.nodes.Find(n=>n.id==known && n.added && n.asset==AtticSource);
                if(original==null) {
                    var matches=file.nodes.FindAll(n=>n.added && n.asset==AtticSource && n.parent=="@room" &&
                        (n.pos-new Vector3(sign*3.9f,2.5f,3.5f)).sqrMagnitude<.000001f &&
                        (n.scale-new Vector3(.9103141f,.8352172f,1)).sqrMagnitude<.000001f &&
                        Quaternion.Angle(n.rot,Quaternion.Euler(0,sign<0 ? 90 : 270,0))<.1f &&
                        file.nodes.Exists(c=>c.id==n.id+"/Window[0]" && (c.scale-new Vector3(.932202041f,.5671542f,.5f)).sqrMagnitude<.000001f));
                    if(matches.Count!=1) continue;
                    original=matches[0];
                }
                string old=original.id;
                foreach(var n in file.nodes) {
                    if(n.id==old || n.id.StartsWith(old+"/",StringComparison.Ordinal)) {
                        n.id=target+n.id.Substring(old.Length); n.added=false; n.asset=null;
                    }
                    if(n.parent!=null && (n.parent==old || n.parent.StartsWith(old+"/",StringComparison.Ordinal)))
                        n.parent=target+n.parent.Substring(old.Length);
                }
            }
            file.groundWindowDefaults=1;
        }
        static bool migratedExampleTested;
        static void TestWindowMigration() {
            if(migratedExampleTested) return;
            var sample=new LayoutFile();
            string source="add/00000000000000000000000000000123";
            var placement=new LayoutNode{id=source,asset=AtticSource,added=true,parent="@room",active=true,
                pos=new Vector3(-3.899994f,2.5f,3.5f),rot=Quaternion.Euler(0,90,0),scale=new Vector3(.9103141f,.8352172f,1),changes=7};
            var pane=new LayoutNode{id=source+"/Window[0]",parent=source,asset=AtticSource,active=true,
                pos=new Vector3(1.11127143e-7f,-1.09913087f,-.0587643534f),scale=new Vector3(.932202041f,.5671542f,.5f),
                rot=Quaternion.identity,changes=3};
            sample.nodes.Add(placement);sample.nodes.Add(pane);MigrateGroundWindows(sample);
            const string target="shell/Ground%20Window%20West[0]";
            if(placement.id!=target || placement.added || pane.parent!=target || pane.id!=target+"/Window[0]" || pane.asset!=null)
                throw new InvalidDataException("Ground window adoption self-test failed.");
            string before=LayoutStore.Encode(sample);
            MigrateGroundWindows(sample);
            if(before!=LayoutStore.Encode(sample)) throw new InvalidDataException("Ground window adoption changed on second pass.");
            migratedExampleTested=true;
        }
        void Queue(LayoutFile file) {
            file.Validate(); MigrateGroundWindows(file); file.Validate(); generation++; drafts.Clear();failureReason.Clear();
            waiting.Clear(); failed.Clear(); constructing.Clear();
            foreach(var row in file.nodes) {
                var n=MigrateStash(row);
                if(n!=row) LodgePlugin.Log.LogInfo("Retired obsolete stash holder material assignment.");
                if(n==null) continue;
                waiting.Add(n.id,n);
            }
        }
        const string LegacyStashFinish="prop/a14276bc84b459e4ba05d09e73cf24ab/Item_Chest_01%28Clone%29[0]/Chest%2003%20%C2%B7%20stash%20finish[0]";
        static LayoutNode MigrateStash(LayoutNode row) {
            if(row.id!=LegacyStashFinish || row.added || (row.changes&LayoutNode.Materials)==0) return row;
            var rest=row.WithoutMaterials();
            rest.materials=null;
            return rest.changes==0 ? null : rest;
        }
        static void TestStashMigration() {
            var obsolete=new LayoutNode{id=LegacyStashFinish, parent="@room", changes=LayoutNode.Materials, materials=new[]{"old"}};
            if(MigrateStash(obsolete)!=null) throw new InvalidDataException("Obsolete stash finish migration failed.");
            obsolete.changes|=LayoutNode.Pose;obsolete.rot=Quaternion.identity;obsolete.pos=Vector3.right;
            var kept=MigrateStash(obsolete);
            var neighbour=new LayoutNode{id=LegacyStashFinish+"/Body[0]",parent="@room",changes=LayoutNode.Materials,materials=new[]{"custom"}};
            if(kept==null || kept.changes!=LayoutNode.Pose || kept.pos!=obsolete.pos || MigrateStash(kept)!=kept ||
                MigrateStash(neighbour)!=neighbour || obsolete.materials[0]!="old") throw new InvalidDataException("Mixed stash override migration failed.");
            var live=new LayoutNode{id=neighbour.id,parent=neighbour.parent,changes=LayoutNode.Pose,pos=Vector3.right,rot=Quaternion.identity};
            var merged=neighbour.WithLiveFields(live);
            if(merged.changes!=(LayoutNode.Materials|LayoutNode.Pose) || merged.pos!=live.pos ||
                merged.materials[0]!="custom") throw new InvalidDataException("Pending row field preservation failed.");
            var sample=new LayoutFile();sample.nodes.Add(kept);sample.nodes.Add(merged);
            LayoutStore.Verify(LayoutStore.Encode(sample),sample);
        }
        internal string[] PendingRows() {
            var keys=new SortedSet<string>(waiting.Keys,StringComparer.Ordinal);
            keys.UnionWith(failed.Keys); return new List<string>(keys).ToArray();
        }
        internal string RowReason(string id) {
            string reason;
            return failureReason.TryGetValue(id,out reason) ? reason :
                constructing.Contains(id) ? "Loading placement" : "Waiting for target, parent, or material";
        }
        internal void RetryRow(string id) {
            LayoutNode n;
            if(failed.TryGetValue(id,out n)) {
                failed.Remove(id); failureReason.Remove(id); constructing.Remove(id); waiting[id]=n;
            } else if(!waiting.ContainsKey(id)) return;
            if(constructing.Contains(id)) {Report("Placement is already loading.");return;}
            requestedMaterials.Clear();Index();ApplyWaiting();
            Report(waiting.ContainsKey(id) || failed.ContainsKey(id) ? RowReason(id) : "Applied "+id,
                waiting.ContainsKey(id) || failed.ContainsKey(id) ? Outcome.Warning : Outcome.Success);
        }
        internal void DiscardRow(string id) {
            LayoutNode n;
            if(!failed.TryGetValue(id,out n) && !waiting.TryGetValue(id,out n)) return;
            if(n.added) {
                foreach(var row in Snapshot().nodes) if(row.id!=id && (row.id.StartsWith(id+"/",StringComparison.Ordinal) || row.parent==id))
                    throw new InvalidOperationException("This placement has dependent rows. Resolve those first.");
            }
            Checkpoint();
            if(!waiting.ContainsKey(id) && !failed.ContainsKey(id)) {Report("Row already applied.");return;}
            waiting.Remove(id); failed.Remove(id); failureReason.Remove(id); constructing.Remove(id);drafts.Remove(id);
            Report("Discarded pending row in memory. Undo restores it. Export to save.",Outcome.Success);
        }
        void ApplyWaiting() {
            if(waiting.Count==0) return;
            foreach(var n in new List<LayoutNode>(waiting.Values)) {
                Entry e;
                if(!entries.TryGetValue(n.id,out e) || !e.t) {
                    if(n.added && constructing.Add(n.id)) { try { CreateDecoration(n); } catch(Exception ex) { Reject(n,ex.Message); } }
                    continue;
                }
                if(e.original==null) continue;
                if(n.asset!=null && e.asset!=n.asset) { Reject(n,"asset differs from the recorded asset"); continue; }
                if((n.changes&LayoutNode.Parent)!=0 && n.parent!="@room" &&
                    (!entries.ContainsKey(n.parent) || !entries[n.parent].t)) continue;
                if((n.changes&LayoutNode.Drake)!=0) {
                    var slots=e.t.GetComponent<LodgeDrakeSlots>();
                    if(!slots || !slots.Ready()) continue;
                }
                var stash=e.t.GetComponent<StashVisual>();
                if(stash && (n.changes&LayoutNode.Materials)!=0 && !e.t.GetComponent<Renderer>()) {
                    if(!stash.ready) continue;
                    if(!stash.legacyBody || stash.legacyBody.sharedMaterials.Length!=n.materials.Length) {
                        KeepStashPose(e,n,"Old stash finish has no unique same-slot body renderer. Saved row retained.");continue;
                    }
                    Entry target;
                    if(!objects.TryGetValue(stash.legacyBody.transform,out target) || target.original==null) continue;
                    if(waiting.ContainsKey(target.id) || failed.ContainsKey(target.id) || assignedMaterials.ContainsKey(target.id)) {
                        KeepStashPose(e,n,"Both legacy and current stash body have overrides. Saved row retained.");continue;
                    }
                    var finish=new LayoutNode{id=target.id,asset=target.asset,changes=LayoutNode.Materials,materials=n.materials};
                    if(!MaterialsReady(finish,target)) continue;
                    try { Apply(target,finish); } catch(Exception ex) {Reject(n,ex.Message);continue;}
                    n.changes&=~LayoutNode.Materials;
                    LodgePlugin.Log.LogInfo("Remapped legacy stash finish to "+target.id);
                }
                if(!MaterialsReady(n,e)) continue;
                try { Apply(e,n); waiting.Remove(n.id); }
                catch(Exception ex) { Reject(n,ex.Message); }
            }
            Physics.SyncTransforms();
        }
        void KeepStashPose(Entry e,LayoutNode row,string reason) {
            try { var rest=row.WithoutMaterials(); if(rest.changes!=0) Apply(e,rest); }
            catch(Exception ex) {reason+=" Other fields: "+ex.Message;}
            Reject(row,reason);
        }
        readonly Dictionary<string,string> failureReason=new Dictionary<string,string>();
        internal string FailedLabel(string id) {
            LayoutNode n; string why;
            if(!failed.TryGetValue(id,out n)) return id;
            var row=NativeLibrary.Record(n.asset??"");
            return (row==null ? "Placement" : row.name)+" · "+id.Substring(4,6)+" · "+(failureReason.TryGetValue(id,out why) ? why : "Unavailable");
        }
        readonly HashSet<string> drafts=new HashSet<string>();
        void Reject(LayoutNode n,string reason) {
            if(drafts.Remove(n.id) && !entries.ContainsKey(n.id)) {
                PurgeAddition(n.id); Report("Placement cancelled: "+reason,Outcome.Unavailable); return;
            }
            waiting.Remove(n.id); failed[n.id]=n;failureReason[n.id]=reason;
            Report("Layout "+n.id+" was not fully applied: "+reason,Outcome.Warning);
        }
        readonly Dictionary<string,Material> materialByKey=new Dictionary<string,Material>(StringComparer.Ordinal);
        readonly HashSet<string> requestedMaterials=new HashSet<string>();
        bool MaterialsReady(LayoutNode n,Entry e) {
            if((n.changes&LayoutNode.Mapping)!=0 && e.t.GetComponent<MeshFilter>() &&
                !e.t.GetComponent<MeshFilter>().sharedMesh) return false;
            if((n.changes&LayoutNode.Materials)==0) return true;
            foreach(string key in n.materials) if(key!=null && key.StartsWith("asset:",StringComparison.Ordinal)) {
                if(materialByKey.ContainsKey(key)) continue;
                if(e.originals!=null) foreach(var m in e.originals)
                    if(m && art.MaterialKey(m)==key) { materialByKey[key]=m; break; }
                if(materialByKey.ContainsKey(key)) continue;
                if(requestedMaterials.Add(key)) {
                    string address=key.Substring(6);
                    art.Get<Material>(address,address,delegate(Material m){materialByKey[key]=m;});
                }
                if(!materialByKey.ContainsKey(key)) return false;
            }
            return true;
        }
        Material Resolve(string name,Material[] original) {
            if(string.IsNullOrEmpty(name)) return null;
            Material keyed;
            if(materialByKey.TryGetValue(name,out keyed) && keyed) return keyed;
            if(original!=null) foreach(var m in original) if(m && art.MaterialKey(m)==name) return m;
            Material result=null;
            foreach(var m in Resources.FindObjectsOfTypeAll<Material>()) if(m.name==name) {
                if(result && result!=m) throw new InvalidDataException("Ambiguous material "+name);
                result=m;
            }
            if(!result) throw new InvalidDataException("Material is not resident: "+name);
            return result;
        }
        LocationPose NativePose(Transform target) {
            foreach(var pose in locations) if(pose.host==target) return pose;
            return null;
        }
        // Keep FindPiece and the advanced inspector on the real registered object.
        public GameObject FindPoseHandle(string id) {
            var obj=FindPiece(id);
            if(!obj) return null;
            var pose=NativePose(obj.transform);
            return pose==null ? obj : pose.control.gameObject;
        }
        internal void SetLocalPose(Transform target,Vector3 pos,Quaternion rot,Vector3 size) {
            var pose=NativePose(target);
            if(pose!=null) {
                var parent=target.parent;
                pose.Apply(parent ? parent.TransformPoint(pos) : pos,parent ? parent.rotation*rot : rot,size);
            } else {
                target.localPosition=pos; target.localRotation=rot; target.localScale=size;
            }
        }
        void Apply(Entry e,LayoutNode n) {
            int f=n.changes;
            var t=e.t;
            if(e.root && e.asset==GroupSource) t.name=GroupName(n.groupName);
            if((f&LayoutNode.Parent)!=0) {
                var p=n.parent=="@room" ? (e.root && e.initialParent && !objects.ContainsKey(e.initialParent) ? e.initialParent : transform) : entries[n.parent].t;
                if(t==p || p.IsChildOf(t)) throw new InvalidDataException("Parent cycle");
                if(e.id.StartsWith("location/",StringComparison.Ordinal) && e.root && p!=e.initialParent)
                    throw new InvalidDataException("Native location hosts keep their game parent");
                t.SetParent(p,false);
            }
            var native=(f&(LayoutNode.Pose|LayoutNode.Size))!=0 ? NativePose(t) : null;
            if(native!=null) {
                var pos=t.position; var rot=t.rotation;
                if((f&LayoutNode.Pose)!=0) {
                    var basis=n.parent=="@room" ? transform : t.parent;
                    pos=basis ? basis.TransformPoint(n.pos) : n.pos;
                    rot=basis ? basis.rotation*n.rot : n.rot;
                }
                native.Apply(pos,rot,(f&LayoutNode.Size)!=0 ? n.scale : t.localScale);
            } else if((f&LayoutNode.Pose)!=0) {
                if(n.parent=="@room") t.SetPositionAndRotation(transform.TransformPoint(n.pos),transform.rotation*n.rot);
                else { t.localPosition=n.pos; t.localRotation=n.rot; }
            }
            if((f&LayoutNode.Collision)!=0) {
                var collision=e.root ? t.GetComponent<LodgeCollision>() : null;
                if(!collision) throw new InvalidDataException("Collision control unavailable on "+e.id);
                collision.SetSolid(n.solid.Value);
            }
            if(native==null && (f&LayoutNode.Size)!=0) t.localScale=n.scale;
            if((f&LayoutNode.Materials)!=0) {
                var r=t.GetComponent<Renderer>();
                if(!r) throw new InvalidDataException("No Unity Renderer on target");
                var mats=new Material[n.materials.Length];
                for(int i=0;i<mats.Length;i++) mats[i]=Resolve(n.materials[i],e.originals);
                r.sharedMaterials=mats; assignedMaterials[e.id]=n;
            }
            if((f&LayoutNode.Mapping)!=0) GetComponent<LodgeFinishes>().RestoreUV(t.GetComponent<Renderer>(),n.uv);
            if((f&LayoutNode.Drake)!=0) t.GetComponent<LodgeDrakeSlots>().Assign(n.drake);
            if((f&LayoutNode.Lighting)!=0) {
                var l=t.GetComponent<Light>(); if(!l) throw new InvalidDataException("No Light on target");
                n.light.Apply(l); lightEdits[e.id]=n.light;
            }
            if((f&(LayoutNode.Removed|LayoutNode.Active))!=0) activeOverrides[e.id]=(f&LayoutNode.Removed)==0 && n.active;
            if((f&LayoutNode.Removed)!=0) { t.gameObject.SetActive(false); hiddenRemoved.Add(n.id); }
            else if((f&LayoutNode.Active)!=0) { t.gameObject.SetActive(n.active); hiddenRemoved.Remove(n.id); }
        }
        void Restore(LayoutFile file) {
            file.Validate(); MigrateGroundWindows(file); file.Validate(); Index();
            var keep=new HashSet<string>();
            foreach(var n in file.nodes) if(n.added) keep.Add(n.id);
            foreach(var e in roots.ToArray()) if(e.added && !keep.Contains(e.id)) {
                if(e.t) { DetachPlacedChildren(e.t); e.t.gameObject.SetActive(false); Destroy(e.t.gameObject); }
                ForgetTree(e.id);
            }
            awaitRebuild.Clear();
            foreach(var e in entries.Values) {
                if(!e.t) { awaitRebuild.Add(e.id); continue; }
                if(e.original==null) continue;
                var original=e.original;
                original.changes=Read(e).Difference(original);
                if(!lightEdits.ContainsKey(e.id)) original.changes &= ~LayoutNode.Lighting;
                if(e.t.parent!=e.initialParent) e.t.SetParent(e.initialParent,true);
                original.changes &= ~LayoutNode.Parent;
                if((original.changes&LayoutNode.Materials)!=0 && e.originals!=null) {
                    e.t.GetComponent<Renderer>().sharedMaterials=e.originals;
                    original.changes &= ~LayoutNode.Materials;
                }
                Apply(e,original);
            }
            hiddenRemoved.Clear(); assignedMaterials.Clear(); lightEdits.Clear(); activeOverrides.Clear();
            Queue(file); ApplyWaiting();
            foreach(var loc in locations) loc.Sync();
            Physics.SyncTransforms();
        }
        // Track complete furniture handles while Explorer is visible. Snapshot only at the
        // beginning/end of a gesture. Child or material experiments can use a manual checkpoint.
        struct PoseSample {
            internal Vector3 pos,scale;
            internal Quaternion rot;
            internal bool active;
            internal PoseSample(Transform t,LocationPose native) { var pose=native==null ? t : native.control; pos=pose.position; rot=pose.rotation; scale=pose.localScale; active=t.gameObject.activeSelf; }
            internal bool Changed(PoseSample p) {
                return active!=p.active || (pos-p.pos).sqrMagnitude>1e-8f || (scale-p.scale).sqrMagnitude>1e-8f ||
                    Quaternion.Angle(rot,p.rot)>.02f;
            }
        }
        readonly Dictionary<string,PoseSample> observed=new Dictionary<string,PoseSample>();
        LayoutFile beforeGesture;
        bool dragging;
        float nextObserve,lastDrag;
        readonly HashSet<string> touched=new HashSet<string>();
        void FinishGesture() {
            if(beforeGesture!=null) {
                // Include an edit followed immediately by Undo or by closing the inspector.
                foreach(var e in roots) {
                    PoseSample old;
                    if(e.t && observed.TryGetValue(e.id,out old) && new PoseSample(e.t,NativePose(e.t)).Changed(old)) touched.Add(e.id);
                }
                if(touched.Count!=0) {
                    var previous=Snapshot();
                    const int mask=LayoutNode.Pose|LayoutNode.Size|LayoutNode.Active;
                    foreach(string id in touched) {
                        var now=previous.nodes.Find(delegate(LayoutNode n){return n.id==id;});
                        var old=beforeGesture.nodes.Find(delegate(LayoutNode n){return n.id==id;});
                        if(now==null) { if(old!=null) previous.nodes.Add(old); continue; }
                        if(old!=null) { now.pos=old.pos; now.rot=old.rot; now.scale=old.scale; now.active=old.active; }
                        now.changes=(now.changes&~mask)|(old==null ? 0 : old.changes&mask);
                        if(now.changes==0 && !now.added) previous.nodes.Remove(now);
                    }
                    undo.Push(previous); redo.Clear();
                }
            }
            touched.Clear(); dragging=false; beforeGesture=null; observed.Clear();
        }
        void WatchEdits() {
            if(Time.unscaledTime<nextObserve) return;
            nextObserve=Time.unscaledTime+.12f;
            if(!LodgeInput.ExplorerOpen()) { FinishGesture(); return; }
            if(beforeGesture==null) beforeGesture=Snapshot();
            bool changed=false;
            foreach(var e in roots) if(e.t) {
                var sample=new PoseSample(e.t,NativePose(e.t)); PoseSample old;
                if(observed.TryGetValue(e.id,out old) && sample.Changed(old)) { changed=true; touched.Add(e.id); }
                observed[e.id]=sample;
            }
            if(changed) { dragging=true; lastDrag=Time.unscaledTime; }
            else if(dragging && Time.unscaledTime-lastDrag>=.7f) FinishGesture();
        }
        public void RetryPending() {
            foreach(var pair in failed) {waiting[pair.Key]=pair.Value;constructing.Remove(pair.Key);failureReason.Remove(pair.Key);}
            failed.Clear(); requestedMaterials.Clear(); Index(); ApplyWaiting();
            Report("Waiting for "+waiting.Count+" layout rows; "+failed.Count+" unresolved.", waiting.Count+failed.Count==0 ? Outcome.Success : Outcome.Warning);
        }
        public void Checkpoint() { FinishGesture(); undo.Push(Snapshot()); redo.Clear(); Report("Checkpoint "+undo.Count+" captured."); }
        public void Undo() {
            FinishGesture();
            if(undo.Count==0) { Report("No checkpoint. Use Checkpoint before an edit."); return; }
            var current=Snapshot(); Restore(undo.Peek()); undo.Pop(); redo.Push(current); Report("Checkpoint restored.");
        }
        public void Redo() {
            FinishGesture();
            if(redo.Count==0) { Report("No redo available."); return; }
            var current=Snapshot(); Restore(redo.Peek()); redo.Pop(); undo.Push(current); Report("Edit reapplied.");
        }
        public void RestoreHierarchy(string id) {
            FinishGesture();
            if(!entries.ContainsKey(id)) throw new ArgumentException("Unknown stable ID "+id);
            var current=Snapshot(); var target=undo.Count!=0 ? undo.Peek() : new LayoutFile();
            var result=new LayoutFile();
            foreach(var n in current.nodes) if(!InBranch(n.id,id)) result.nodes.Add(n);
            foreach(var n in target.nodes) if(InBranch(n.id,id)) result.nodes.Add(n);
            undo.Push(current); redo.Clear(); Restore(result); Report("Restored "+id);
        }
        bool InBranch(string candidate,string id) {
            if(candidate==id || candidate.StartsWith(id+"/",StringComparison.Ordinal)) return true;
            Entry e,p;
            return entries.TryGetValue(candidate,out e) && e.t && entries.TryGetValue(id,out p) && p.t && e.t.IsChildOf(p.t);
        }
        public void RestoreDefaults() {
            var furnished=LayoutStore.FurnishedDefault();
            FinishGesture();
            var backup=Snapshot();
            if(File.Exists(LayoutStore.Active)) File.Move(LayoutStore.Active,Path.Combine(LayoutDirectory,"backup-"+LayoutStore.Stamp()+".json"));
            undo.Push(backup); redo.Clear(); Restore(furnished); activeDamaged=false;
            Report("Default arrangement selected. Re-enter to recreate any destroyed original.");
        }
        public void ImportFile(string filename) {
            var file=LayoutStore.Read(LayoutStore.FromName(filename));
            FinishGesture();
            var previous=Snapshot(); Restore(file); undo.Push(previous); redo.Clear();
            Report("Processed "+filename+" for this visit. Waiting: "+waiting.Count+", failed: "+failed.Count, waiting.Count+failed.Count==0 ? Outcome.Success : Outcome.Warning);
        }
        public void Export() {
            try { ExportChecked(); }
            catch(Exception ex) { Report("Export failed: "+ex.Message,Outcome.Error); LodgePlugin.Log.LogError(ex); }
        }
        void ExportChecked() {
            if(activeDamaged) { Report("Export blocked to preserve unreadable active.json. RestoreDefaults archives it first.",Outcome.Error); return; }
            GetComponent<LodgeFinishes>().Cancel();
            LayoutStore.EnsureTested();
            var file=Snapshot();
            string json=LayoutStore.Encode(file),stamp=LayoutStore.Stamp();
            Directory.CreateDirectory(LayoutDirectory);
            string prefix=Path.Combine(LayoutDirectory,"layout-"+stamp);
            LayoutStore.WriteSnapshot(prefix+".json",json,file);
            WriteSurvey(prefix+".tsv");
            LodgePlugin.Instance.SnapshotExterior(prefix);
            // Snapshot retains every saved waiting or failed row under its original identity.
            foreach(var pending in waiting.Values) if(pending.added && drafts.Contains(pending.id)) {
                Report("Wrote diagnostic snapshot; active layout retained while "+pending.id+" is loading.",Outcome.Warning); return;
            }
            LayoutStore.Activate(json,stamp,file);
            LayoutStore.Verify(File.ReadAllText(LayoutStore.Active),file);
            Report("Exported "+prefix+" (.json + .tsv); active.json updated; "+file.nodes.Count+
                " overrides, "+waiting.Count+" waiting, "+failed.Count+" unresolved.", waiting.Count+failed.Count==0 ? Outcome.Success : Outcome.Warning);
        }
        public void Diagnose() {
            var map=new Dictionary<Transform,string>();
            foreach(var e in roots) if(e.t && !e.id.StartsWith("shell/",StringComparison.Ordinal)) map.Add(e.t,e.id);
            foreach(var pose in locations) if(pose.host) {
                LodgePlugin.Log.LogInfo(pose.control.name+" · model pose commits "+pose.commits+
                    " · host "+pose.host.position.ToString("F3")+" · edit handle "+pose.control.position.ToString("F3"));
                var specs=pose.host.GetComponentsInChildren<Awaken.TG.Main.Locations.Regrowables.VegetationRegrowableSpec>(true);
                if(specs.Length==0 && pose.control.name.IndexOf("cabinet",StringComparison.OrdinalIgnoreCase)>=0)
                    LodgePlugin.Log.LogInfo(pose.control.name+" · no VegetationRegrowableSpec under registered view");
                foreach(var spec in specs) {
                    var regrow=spec.InteractableWithHero as Awaken.TG.Main.Locations.Regrowables.Regrowable;
                    Awaken.TG.Main.Locations.Regrowables.Regrowable registered;
                    bool initialized=regrow!=null && Awaken.TG.Main.Locations.Regrowables.Regrowable.TryGetById(regrow.Id,out registered) &&
                        ReferenceEquals(registered,regrow);
                    LodgePlugin.Log.LogInfo("Regrowth "+FullPath(spec.transform)+" · enabled "+spec.isActiveAndEnabled+
                        " · instance "+(regrow!=null)+" · registered "+initialized+" · interactable "+(initialized && regrow.Interactable));
                }
            }
            LodgeRendering.Inspect(map,true);
            var site=LodgePlugin.Instance.VisibleSite;
            if(site!=null) LodgePlugin.Log.LogInfo(site.TextureStatus);
            var unresolved=new List<string>(waiting.Keys); unresolved.AddRange(failed.Keys);
            Report("Diagnostics in LogOutput.log. Explorer input lock="+LodgeInput.ExplorerOpen()+
                "; unresolved IDs: "+string.Join(", ",unresolved.ToArray()));
        }
        static string Vec(Vector3 v) { return v.x.ToString("R",CultureInfo.InvariantCulture)+","+v.y.ToString("R",CultureInfo.InvariantCulture)+","+v.z.ToString("R",CultureInfo.InvariantCulture); }
        static string FullPath(Transform t) {
            string path=Segment(t); for(var p=t.parent;p;p=p.parent) path=Segment(p)+"/"+path;
            return t.gameObject.scene.name+"/"+path;
        }
        static string Row(params string[] columns) {
            for(int i=0;i<columns.Length;i++) columns[i]=(columns[i]??"").Replace("\t","\\t").Replace("\n","\\n").Replace("\r","\\r");
            return string.Join("\t",columns);
        }
        void WriteSurvey(string path) {
            var owners=new Dictionary<Transform,string>();
            foreach(var e in roots) if(e.t) owners.Add(e.t,e.id);
            var drake=new Dictionary<Transform,SortedSet<string>>();
            try { drake=LodgeRendering.Inspect(owners,false); }
            catch(Exception ex) { LodgePlugin.Log.LogWarning("Drake material survey unavailable: "+ex); }
            var lines=new List<string>{"id\towner\tasset\tparent\tscene hierarchy\tlocal position\tlocal rotation (deg)\tlocal scale\troom position\troom rotation (deg)\tactiveSelf\tactiveInHierarchy\tadded\tremoved\tUnity materials\tlight\tDrake submesh material keys"};
            foreach(var id in new SortedSet<string>(entries.Keys,StringComparer.Ordinal)) {
                var e=entries[id]; var t=e.t;
                if(!t) { lines.Add(Row(id,e.owner,e.asset,null,null,null,null,null,null,null,null,null,e.added.ToString(),"True","","","")); continue; }
                var n=Read(e); SortedSet<string> slots; drake.TryGetValue(t,out slots);
                lines.Add(Row(id,e.owner,e.asset,n.parent,FullPath(t),Vec(t.localPosition),Vec(t.localEulerAngles),Vec(t.localScale),
                    Vec(transform.InverseTransformPoint(t.position)),Vec((Quaternion.Inverse(transform.rotation)*t.rotation).eulerAngles),
                    n.active.ToString(),t.gameObject.activeInHierarchy.ToString(),e.owner.StartsWith("add/").ToString(),
                    hiddenRemoved.Contains(id).ToString(),n.materials==null ? "" : string.Join(" | ",n.materials),n.light==null ? "" : JsonUtility.ToJson(n.light),slots==null ? "" : string.Join(" | ",new List<string>(slots).ToArray())));
            }
            File.WriteAllLines(path,lines.ToArray(),Encoding.UTF8);
        }
        public GameObject FindPiece(string id) {
            Index(); Entry e;
            return entries.TryGetValue(id,out e) && e.t ? e.t.gameObject : null;
        }
        public string IdOf(GameObject picked) {
            Index();
            for(var t=picked ? picked.transform : null;t;t=t.parent) {
                Entry e; if(objects.TryGetValue(t,out e)) return e.id;
            }
            return "";
        }
        public void SetDrakeMaterial(string id,int slot,string materialGuid) {
            Entry e;
            if(!entries.TryGetValue(id,out e) || !e.t || !IsGuid(materialGuid)) throw new ArgumentException("Use a renderer node ID from the TSV and native material GUID.");
            var binding=e.t.GetComponent<LodgeDrakeSlots>();
            if(!binding || binding.keys==null || slot<0 || slot>=binding.keys.Length || !binding.Ready())
                throw new ArgumentException("No registered Drake slot here. Select the renderer row with material keys.");
            var keys=(string[])binding.keys.Clone(); keys[slot]=materialGuid;
            Checkpoint(); binding.Assign(keys);
        }
        public void SetMaterial(string id,int slot,string materialGuid) {
            Entry e;
            if(!entries.TryGetValue(id,out e) || !e.t || !IsGuid(materialGuid)) throw new ArgumentException("Use an indexed object ID and native material GUID.");
            var r=e.t.GetComponent<Renderer>();
            if(!r || slot<0 || slot>=r.sharedMaterials.Length) throw new ArgumentException("No such Unity material slot");
            art.Get<Material>(materialGuid,materialGuid,delegate(Material m) {
                if(!this || !r) return;
                Checkpoint(); var slots=r.sharedMaterials; slots[slot]=m; r.sharedMaterials=slots;
            });
        }
        readonly HashSet<string> initialPlacement=new HashSet<string>();
        static Vector3 DuplicateOffset(Vector3 p) {
            return Vector3.right*(p.x>0 ? -.42f : .42f);
        }
        internal const string Candle="8d5b8bb475203bd44a6a0867b3174b9f";
        public void AddDecoration(string prefabGuid) {
            prefabGuid=(prefabGuid??"").Trim().ToLowerInvariant();
            if(!IsGuid(prefabGuid)) throw new ArgumentException("Paste a 32-digit native asset GUID.");
            if(LodgeAsset.Listed(prefabGuid) || meshes.ContainsKey(prefabGuid)) { PlaceNew(prefabGuid); return; }
            int revision=generation;
            ResolveDecoration(prefabGuid,delegate { if(this && revision==generation) PlaceNew(prefabGuid); });
        }
        public void IdentifyDecoration(string guid) {
            guid=(guid??"").Trim().ToLowerInvariant();
            if(!IsGuid(guid)) throw new ArgumentException("Paste a 32-digit native GUID.");
            var recipe=Array.Find(LodgeAsset.Catalog,delegate(LodgeAsset a){return a.guid==guid;});
            if(recipe!=null) { Report(recipe.name+" · catalog decoration"); return; }
            ResolveDecoration(guid,null);
        }
        void ResolveDecoration(string guid,Action place) {
            art.Get<GameObject>(guid,guid,delegate(GameObject prefab) {
                if(!this) return;
                string why;
                if(!IsDecoration(prefab,out why,true)) { Report("Cannot add "+prefab.name+": "+why,Outcome.Unavailable); return; }
                if(!prefab.GetComponentInChildren<Renderer>(true) &&
                    !prefab.GetComponentInChildren<Awaken.ECS.DrakeRenderer.Authoring.DrakeMeshRenderer>(true)) {
                    Report(prefab.name+" has no decorative renderer.",Outcome.Unavailable); return;
                }
                Report(prefab.name+" · decorative prefab");
                if(place!=null) place();
            },delegate(string reason){ if(this) Report(reason,Outcome.Unavailable); });
        }
        internal void PlaceNew(string prefabGuid) {
            var hero=Awaken.TG.Main.Heroes.Hero.Current;
            var p=hero==null ? new Vector3(0,0,2) : transform.InverseTransformPoint(hero.Coords);
            var camera=LodgePicking.CameraForView();
            var dir=camera ? transform.InverseTransformDirection(camera.transform.forward) : Vector3.forward;
            dir.y=0; p+=dir.normalized*1.15f;
            p.x=Mathf.Clamp(p.x,-3.25f,3.25f); p.z=Mathf.Clamp(p.z,.8f,9.2f);
            if(p.y>=LodgeBuilder.Deck-.45f && p.x>1.48f && p.z>2.1f && p.z<7.6f) p.x=1.25f;
            bool found=false;
            if(hero!=null) {
                var above=transform.TransformPoint(new Vector3(p.x,0,p.z));
                above.y=hero.Coords.y+.85f;
                float nearest=float.PositiveInfinity;
                foreach(var hit in Physics.RaycastAll(above,Vector3.down,1.8f,~0,QueryTriggerInteraction.Ignore)) {
                    var floor=hit.collider.transform;
                    if(!floor.IsChildOf(transform) || (floor.name!="Ground floor" && floor.name!="Attic floor") || hit.distance>=nearest || hit.normal.y<.6f) continue;
                    p.y=transform.InverseTransformPoint(hit.point).y; nearest=hit.distance; found=true;
                }
            }
            if(!found) p.y=p.y>=LodgeBuilder.Deck-.45f ? LodgeBuilder.Deck : 0;
            p.y+=.22f;
            AddAt(prefabGuid,transform.TransformPoint(p),transform.rotation,Vector3.one,true);
        }
        internal void AddAt(string guid,Vector3 world,Quaternion rotation,Vector3 scale,bool seat=false) {
            if(!MeshDesign.IsKey(guid)) throw new ArgumentException("Invalid decoration source.");
            Checkpoint();
            var n=new LayoutNode{id="add/"+Guid.NewGuid().ToString("N"),asset=guid,added=true,wick=guid==Candle,active=true,parent="@room",
                pos=transform.InverseTransformPoint(world),rot=Quaternion.Inverse(transform.rotation)*rotation,scale=scale,
                changes=LayoutNode.Pose|LayoutNode.Size|LayoutNode.Active};
            if(seat && guid!=GroupSource) initialPlacement.Add(n.id);
            drafts.Add(n.id); SelectedId=n.id; waiting.Add(n.id,n); ApplyWaiting();
        }
        // Rebuild from the native visual asset. Only copy layout state from the live object.
        public void DuplicateDecoration(GameObject picked) {
            Index();
            Entry e;
            if(!picked || !entries.TryGetValue(IdOf(picked),out e)) throw new ArgumentException("Pick a lodge decoration.");
            var owner=entries[e.owner]; Transform body;
            if(owner.asset==GroupSource || owner.asset==AtticSource || owner.asset==GroundSource || CanCopyAttic(owner.t.gameObject)) { CopyAssembly(owner); return; }
            if(!sources.TryGetValue(owner.t,out body)) {
                if(!owner.added && (owner.asset==null || !meshes.ContainsKey(owner.asset))) throw new ArgumentException("This piece has no decoration recipe.");
                body=owner.t;
            }
            if(!body || !MeshDesign.IsKey(owner.asset)) throw new ArgumentException("Missing source visual.");
            Checkpoint();
            string id="add/"+Guid.NewGuid().ToString("N");
            var rootRow=new LayoutNode{id=id,asset=owner.asset,added=true,parent="@room",active=body.gameObject.activeInHierarchy,
                pos=transform.InverseTransformPoint(body.position)+DuplicateOffset(transform.InverseTransformPoint(body.position)),rot=Quaternion.Inverse(transform.rotation)*body.rotation,
                scale=body.lossyScale,changes=LayoutNode.Pose|LayoutNode.Size|LayoutNode.Active};
            rootRow.wick=owner.asset==Candle && body.Find("Candlelight")!=null;
            string baseId=objects[body].id;
            foreach(var entry in entries.Values) {
                if(entry.owner!=owner.id || !entry.t || (entry.t!=body && !entry.t.IsChildOf(body))) continue;
                var row=Read(entry);
                Lamp edited; row.light=lightEdits.TryGetValue(entry.id,out edited) ? edited : entry.original.light;
                int changes=row.Difference(entry.original);
                if(entry.t==body) {
                    int f=changes&(LayoutNode.Materials|LayoutNode.Drake|LayoutNode.Lighting|LayoutNode.Mapping); rootRow.uv=row.uv;
                    if(row.solid.HasValue) {rootRow.solid=row.solid; f|=LayoutNode.Collision;}
                    rootRow.changes|=f; rootRow.materials=row.materials; rootRow.drake=row.drake; rootRow.light=row.light;
                } else if(changes!=0 && entry.id.StartsWith(baseId+"/",StringComparison.Ordinal)) {
                    if(row.parent!=baseId && !row.parent.StartsWith(baseId+"/",StringComparison.Ordinal)) continue;
                    row.id=id+entry.id.Substring(baseId.Length); row.parent=id+row.parent.Substring(baseId.Length);
                    row.added=false; row.changes=changes; waiting[row.id]=row;
                }
            }
            drafts.Add(id); waiting[id]=rootRow; SelectedId=id; ApplyWaiting(); if(waiting.ContainsKey(id)) Report("Requested duplicate "+id);
        }
        public void DeleteDecoration(string id) {
            Entry e;
            if(!entries.TryGetValue(id,out e)) {
                LayoutNode pending;
                if((waiting.TryGetValue(id,out pending) || failed.TryGetValue(id,out pending)) && pending.added) {
                    Checkpoint(); PurgeAddition(id); return;
                }
                throw new ArgumentException("Unknown decoration.");
            }
            e=entries[e.owner];
            if(!e.added && !Decorations().Contains(e.id)) throw new ArgumentException("Only decorative pieces can be removed here.");
            Checkpoint();
            DetachPlacedChildren(e.t); e.t.gameObject.SetActive(false);
            if(e.added) { Destroy(e.t.gameObject); ForgetTree(e.id); PurgeAddition(e.id); }
            else hiddenRemoved.Add(e.id);
        }
        void PurgeAddition(string id) {
            foreach(var rows in new[]{waiting,failed}) foreach(string key in new List<string>(rows.Keys))
                if(key==id || key.StartsWith(id+"/",StringComparison.Ordinal)) rows.Remove(key);
            failureReason.Remove(id);drafts.Remove(id); initialPlacement.Remove(id); constructing.Remove(id); if(SelectedId==id) SelectedId=null;
        }
        void CreateDecoration(LayoutNode n) {
            int ticket=generation;
            Action<string> failedLoad=delegate(string reason){ if(this && generation==ticket && waiting.ContainsKey(n.id)) Reject(n,reason); };
            if(n.asset==GroupSource) {
                var group=new GameObject("Decoration group"); group.transform.SetParent(transform,false); FinishAddition(group,n); return;
            }
            if(n.asset==AtticSource || n.asset==GroundSource) { MakeAtticCopy(n); return; }
            if(n.asset.StartsWith(MeshDesign.Prefix,StringComparison.Ordinal)) {
                var design=MeshDesign.Decode(n.asset);
                design.Materials(art,delegate(Material[] slots) {
                    if(!this || generation!=ticket || !waiting.ContainsKey(n.id)) return;
                    design.Build(Models,delegate(Mesh mesh,bool owned) {
                        if(!this || generation!=ticket || !waiting.ContainsKey(n.id)) { if(owned) Destroy(mesh); return; }
                        var body=new GameObject("Added "+mesh.name); body.transform.SetParent(transform,false);
                        body.AddComponent<MeshFilter>().sharedMesh=mesh;
                        if(!owned && mesh.isReadable) { mesh=Instantiate(mesh); body.GetComponent<MeshFilter>().sharedMesh=mesh; owned=true; }
                        if(owned) body.AddComponent<LodgeMeshOwner>().owned=mesh;

                        body.AddComponent<MeshRenderer>().sharedMaterials=slots;
                        FinishAddition(body,n);
                        if(slots.Length==1) GetComponent<LodgeFinishes>().RegisterAddition(body,slots[0],mesh);
                    },failedLoad);
                },failedLoad,drafts.Contains(n.id));
                return;
            }
            MeshRecipe recipe;
            if(meshes.TryGetValue(n.asset,out recipe)) {
                LoadRecipeMesh(n.asset,recipe.name,delegate(Mesh mesh) {
                    art.Get<Material>(recipe.materialGuid,recipe.materialName,delegate(Material mat) {
                        if(!this || generation!=ticket || !waiting.ContainsKey(n.id)) return;
                        var body=new GameObject("Added "+recipe.name);
                        body.transform.SetParent(transform,false);
                        body.AddComponent<MeshFilter>().sharedMesh=mesh;
                        var mats=new Material[Mathf.Max(1,mesh.subMeshCount)];
                        for(int i=0;i<mats.Length;i++) mats[i]=mat;
                        body.AddComponent<MeshRenderer>().sharedMaterials=mats;

                        FinishAddition(body,n);
                        if(n.wick) AddWick(body,mesh);
                    },failedLoad);
                },failedLoad);
                return;
            }
            string name;
            if(!prefabNames.TryGetValue(n.asset,out name)) name=n.asset;
            art.Get<GameObject>(n.asset,name,delegate(GameObject prefab) {
                if(!this || generation!=ticket || !waiting.ContainsKey(n.id)) return;
                string reason;
                bool curated=LodgeAsset.Listed(n.asset);
                if(!curated && !IsDecoration(prefab,out reason,true)) { Reject(n,reason); return; }
                var anchor=new GameObject("Lodge decoration staging"); anchor.SetActive(false); anchor.transform.SetParent(transform,false);
                GameObject body=null;
                try {
                    body=Instantiate(prefab,anchor.transform,false);
                    if(curated && !IsDecoration(body,out reason)) {
                        // Catalog entries are visual assets selected by exact GUID. Unknown gameplay
                        // behaviours on the staging copy must never activate or enter the save model.
                        var behaviours=body.GetComponentsInChildren<MonoBehaviour>(true);
                        for(int i=behaviours.Length-1;i>=0;i--)
                            if(behaviours[i] && !Visual(behaviours[i]) && !DrakeHelper(behaviours[i])) DestroyImmediate(behaviours[i]);
                        if(!IsDecoration(body,out reason,true)) throw new InvalidOperationException(reason);
                    }
                    if(body.GetComponentsInChildren<Renderer>(true).Length==0 &&
                        body.GetComponentsInChildren<Awaken.ECS.DrakeRenderer.Authoring.DrakeMeshRenderer>(true).Length==0)
                        throw new InvalidOperationException("No decorative renderer in "+prefab.name);
                    body.SetActive(false); body.transform.SetParent(transform,false);
                    LodgeRendering.Prepare(body);
                    body.name="Added "+prefab.name; FinishAddition(body,n);
                } catch(Exception ex) { if(body) Destroy(body); Reject(n,ex.Message); }
                finally { Destroy(anchor); }
            },failedLoad);
        }
        void LoadRecipeMesh(string guid,string name,Action<Mesh> use,Action<string> fail) {
            Models.Mesh(guid,name,-1,-1,use,delegate(string reason) {
                // Older recipes can still resolve a matching resident mesh or a named child.
                art.MeshAsset(guid,name,use,delegate(string last){fail(reason+" Legacy lookup: "+last);});
            });
        }
        void AddWick(GameObject body,Mesh mesh) {
            var wick=new GameObject("Candlelight"); var t=wick.transform;
            t.SetParent(body.transform,false);
            var b=mesh.bounds; t.localPosition=new Vector3(b.center.x,b.max.y,b.center.z);
            var scale=body.transform.lossyScale;
            t.localScale=new Vector3(1f/Mathf.Max(.001f,Mathf.Abs(scale.x)),1f/Mathf.Max(.001f,Mathf.Abs(scale.y)),1f/Mathf.Max(.001f,Mathf.Abs(scale.z)));
            var l=wick.AddComponent<Light>();
            if(!wick.GetComponent<UnityEngine.Rendering.HighDefinition.HDAdditionalLightData>()) wick.AddComponent<UnityEngine.Rendering.HighDefinition.HDAdditionalLightData>();
            l.type=LightType.Point; l.range=2.3f; l.color=new Color(1,.61f,.3f); l.lightUnit=UnityEngine.Rendering.LightUnit.Lumen; l.intensity=36f;
            art.Get<GameObject>("ae2aa49966f976146b5ddbdb068c6027","VFX_Fire_NoSmoke",delegate(GameObject prefab){
                if(!wick) return;
                var flame=Instantiate(prefab,t,false);
                flame.transform.localPosition=Vector3.zero; flame.transform.localScale=Vector3.one*.055f;
            });
        }
        void FinishAddition(GameObject body,LayoutNode n) {
            body.transform.localPosition=n.pos; body.transform.localRotation=n.rot; body.transform.localScale=n.scale;
            if(initialPlacement.Remove(n.id)) {
                Bounds bounds;
                if(PlacementBounds(body.transform,out bounds)) {
                    var aim=body.transform.position;
                    float height=body.name.IndexOf("cloth",StringComparison.OrdinalIgnoreCase)>=0 || body.name.IndexOf("banner",StringComparison.OrdinalIgnoreCase)>=0 ? .65f : 0;
                    var bottom=new Vector3(bounds.center.x,bounds.min.y,bounds.center.z);
                    body.transform.position+=aim+Vector3.up*height-bottom;
                    n.pos=body.transform.localPosition;
                }
            }
            if(n.asset!=GroupSource && n.asset!=AtticSource && n.asset!=GroundSource)
                body.AddComponent<LodgeCollision>().Build(Models);
            Register(body.transform,n.id,n.asset,true).wick=n.wick; drafts.Remove(n.id);
            if(n.id==SelectedId) Report("Selected "+body.name+" · "+n.id);
            body.SetActive(n.active && (n.changes&LayoutNode.Removed)==0);
        }
        static bool PlacementBounds(Transform t,out Bounds bounds) {
            bounds=new Bounds(); bool any=false;
            foreach(var drake in t.GetComponentsInChildren<Awaken.ECS.DrakeRenderer.Authoring.DrakeMeshRenderer>(true)) {
                var b=drake.WorldBounds;
                var lo=new Vector3(b.Min.x,b.Min.y,b.Min.z);
                var hi=new Vector3(b.Max.x,b.Max.y,b.Max.z);
                if(!LayoutFile.Finite(lo.x,lo.y,lo.z,hi.x,hi.y,hi.z) || (hi-lo).sqrMagnitude<1e-8f) continue;
                if(!any) { bounds=new Bounds(lo,Vector3.zero); any=true; }
                bounds.Encapsulate(lo); bounds.Encapsulate(hi);
            }
            Bounds local;
            if(NativeBounds.Local(t,out local)) {
                for(int i=0;i<8;i++) {
                    var corner=t.TransformPoint((i&1)==0 ? local.min.x : local.max.x,(i&2)==0 ? local.min.y : local.max.y,(i&4)==0 ? local.min.z : local.max.z);
                    if(!any) { bounds=new Bounds(corner,Vector3.zero); any=true; }
                    bounds.Encapsulate(corner);
                }
            }
            return any;
        }
        public string FindDecorationGuids(string name) { return NativeArt.FindPrefabGuids(name); }
        static bool Visual(Component c) {
            return c is Transform || (c && c.GetType().FullName=="UnityEngine.Cloth") || c is Renderer || c is MeshFilter || c is Collider || c is LODGroup ||
                    c is Light || c is ParticleSystem || c is Awaken.ECS.DrakeRenderer.Authoring.DrakeMeshRenderer ||
                    c is Awaken.ECS.DrakeRenderer.Authoring.DrakeLodGroup ||
                    c is UnityEngine.Rendering.HighDefinition.HDAdditionalLightData;
        }
        static bool DrakeHelper(Component c) {
            return c is Awaken.ECS.Authoring.LinkedEntities.LinkedEntitiesAccess ||
                c is Awaken.ECS.Authoring.LinkedEntities.SharedLinkedEntitiesLifetime ||
                c is Awaken.ECS.Authoring.LinkedEntities.LinkedEntityLifetime;
        }
        internal static bool IsDecoration(GameObject prefab,out string reason,bool freshCatalogAsset=false) {
            foreach(var c in prefab.GetComponentsInChildren<Component>(true)) {
                if(Visual(c) || (freshCatalogAsset && DrakeHelper(c))) continue;
                reason="Unsupported decorative component "+(c ? c.GetType().FullName : "(missing script)")+" on "+prefab.name; return false;
            }
            reason=null; return true;
        }
        // Accept a scene instance explicitly. Only ordinary decorative clones with a verified
        // source asset can become persistent. An unrelated or functional object is never moved.
        public void AdoptDecoration(GameObject instance,string prefabGuid) {
            if(!instance || !instance.scene.IsValid() || !IsGuid(prefabGuid)) throw new ArgumentException("Supply a scene clone and its native prefab GUID.");
            if(objects.ContainsKey(instance.transform)) throw new ArgumentException("Already registered.");
            string reason;
            if(!IsDecoration(instance,out reason)) throw new ArgumentException(reason+"; use AddDecoration for Drake prefabs.");
            art.Get<GameObject>(prefabGuid,prefabGuid,delegate(GameObject prefab) {
                if(!this || !instance) return;
                string why=null;
                if(!IsDecoration(prefab,out why) || instance.name.Replace("(Clone)","").Trim()!=prefab.name ||
                    !SameShape(instance.transform,prefab.transform)) { Report("Adoption refused: "+(why??"source prefab does not match")); return; }
                Checkpoint();
                var t=instance.transform;
                t.SetParent(null,true); SceneManager.MoveGameObjectToScene(instance,gameObject.scene); t.SetParent(transform,true);
                instance.AddComponent<LodgeCollision>().Build(Models);
                var e=Register(t,"add/"+Guid.NewGuid().ToString("N"),prefabGuid,true);
                Report("Adopted "+e.id+". Edit child details after adoption.");
            });
        }
        static bool SameShape(Transform a,Transform b) {
            if(a.childCount!=b.childCount) return false;
            var ma=a.GetComponent<MeshFilter>(); var mb=b.GetComponent<MeshFilter>();
            if((bool)ma!=(bool)mb || (ma && ma.sharedMesh!=mb.sharedMesh)) return false;
            for(int i=0;i<a.childCount;i++) if(a.GetChild(i).name!=b.GetChild(i).name || !SameShape(a.GetChild(i),b.GetChild(i))) return false;
            return true;
        }
    }
    public sealed class LodgeStamp : MonoBehaviour {
        [SerializeField] string prefab;
        [NonSerialized] bool source;
        internal void Configure(string guid) { prefab=guid; source=true; }
        void Start() {
            if(source || !LodgeEditor.Current || string.IsNullOrEmpty(prefab)) return;
            try { LodgeEditor.Current.AddAt(prefab,transform.position,transform.rotation,transform.lossyScale); }
            finally { Destroy(gameObject); }
        }
    }
}
