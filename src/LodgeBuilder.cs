using System;
using UnityEngine;
using UnityEngine.SceneManagement;
using Awaken.TG.Main.Heroes;
using Object=UnityEngine.Object;

namespace GiantNestLodge {
    sealed partial class LodgeBuilder : IDisposable {
        internal static readonly Vector3 RoomOrigin=LodgePlugin.Doorstep+Vector3.up*128f;
        internal static readonly Vector3 Entry=RoomOrigin+new Vector3(0,.09f,1.1f);
        internal readonly Scene Scene;
        readonly GameObject root;
        readonly LodgeTextures textures=new LodgeTextures();
        internal Transform Root { get { return root.transform; } }
        internal string TextureStatus { get { return textures.Summary(); } }
        bool streamWarning;
        internal void Stream(bool visible) {
            try { textures.Refresh(root,furniture.locationViews,visible ? LodgePlugin.Instance.MipLevel : -1); }
            catch(Exception ex) {
                if(!streamWarning) LodgePlugin.Log.LogWarning("Texture discovery in "+Scene.name+": "+ex);
                streamWarning=true;
            }
        }
        internal LodgeFinishes Finishes { get; private set; }
        internal readonly NativeArt art=new NativeArt();
        readonly NativeFurniture furniture;
        internal LodgeEditor Editor { get; private set; }
        internal const float Deck=3.65f;

        internal LodgeBuilder(Scene scene,Vector3 at,Quaternion facing) {
            Scene=scene;
            root=new GameObject("Giant Nest lodge");
            SceneManager.MoveGameObjectToScene(root,scene);
            root.transform.SetPositionAndRotation(at,facing);
            if(scene.name==LodgeScene.Name) {
                Editor=root.AddComponent<LodgeEditor>();
                Editor.Models=Models; Editor.Initialize(art);
            }
            Finishes=root.AddComponent<LodgeFinishes>(); Finishes.Initialize(this,art);
            furniture=new NativeFurniture(root.transform,art,Editor);
        }
        internal bool InRoom(Vector3 point) {
            var p=root.transform.InverseTransformPoint(point);
            return Mathf.Abs(p.x)<4.35f && p.z>-.5f && p.z<10.65f && p.y>-.65f && p.y<8.8f;
        }
        internal void RefreshMaterials() { art.RetryResident(); }
        float auditAt;
        int checks;
        internal void Furnish() {
            furniture.SpawnLocations();
            if(checks<2 && Time.unscaledTime>=auditAt) {
                auditAt=Time.unscaledTime+6f; checks++;
                if(checks==2) AuditLayout();
            }
        }
        internal string ExportLayout() {
            var rows=new System.Collections.Generic.List<string>();
            rows.Add("Hierarchy\tRoom position XYZ\tRoom rotation XYZ\tLocal scale XYZ\tMaterials");
            var seen=new System.Collections.Generic.HashSet<Transform>();
            ExportTree(root.transform,rows,seen);
            foreach(var view in furniture.locationViews) if(view) ExportTree(view,rows,seen);
            string file=System.IO.Path.Combine(BepInEx.Paths.BepInExRootPath,
                "GiantNest-layout-"+DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")+".tsv");
            System.IO.File.WriteAllLines(file,rows.ToArray());
            return file;
        }
        void ExportTree(Transform tree,System.Collections.Generic.List<string> rows,System.Collections.Generic.HashSet<Transform> seen) {
            foreach(var t in tree.GetComponentsInChildren<Transform>(true)) {
                if(!seen.Add(t)) continue;
                string path=t.name;
                for(var p=t.parent;p && t!=tree;p=p.parent){ path=p.name+"/"+path; if(p==tree)break; }
                var r=t.GetComponent<Renderer>();
                var names=new System.Collections.Generic.List<string>();
                if(r) foreach(var mat in r.sharedMaterials) if(mat) names.Add(mat.name);
                rows.Add(string.Join("\t",new[]{path,root.transform.InverseTransformPoint(t.position).ToString("F3"),
                    (Quaternion.Inverse(root.transform.rotation)*t.rotation).eulerAngles.ToString("F2"),
                    t.localScale.ToString("F3"),string.Join(", ",names.ToArray())}));
            }
        }
        void AuditLayout() {
            Physics.SyncTransforms();
            var blocked=new System.Collections.Generic.HashSet<string>();
            for(int i=0;i<=28;i++) {
                float t=i/28f;
                var foot=root.transform.TransformPoint(2.64f,Deck*t,Mathf.Lerp(2.85f,7.25f,t));
                foreach(var hit in Physics.OverlapCapsule(foot+Vector3.up*.72f,foot+Vector3.up*1.78f,
                    .28f,~0,QueryTriggerInteraction.Ignore)) {
                    if(hit.gameObject.scene==Scene && (Hero.Current==null || (hit.bounds.center-Hero.Current.Coords).sqrMagnitude>1f))
                        blocked.Add(hit.name);
                }
            }
            LodgePlugin.Log.LogInfo("Stair standing sweep: "+(blocked.Count==0 ? "clear" : string.Join(", ",new System.Collections.Generic.List<string>(blocked).ToArray())));
            AssetSurvey.CheckInterior(RoomOrigin,Deck);
        }
        GameObject footing;
        internal float BuildLift { get; private set; }
        internal void RefitFooting() {
            Physics.SyncTransforms();
            // Footing follows the downhill edge without shifting the saved door or its facing.
            float depth=.8f;
            int unsupported=0;
            foreach(float x in new[]{-2.63f,2.63f}) foreach(float z in new[]{1.37f,5f,8.62f}) {
                Vector3 corner=root.transform.TransformPoint(x,0,z);
                float best=float.PositiveInfinity;
                foreach(var hit in Physics.RaycastAll(corner+Vector3.up*3,Vector3.down,9f,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore)) {
                    if(hit.collider.transform.IsChildOf(root.transform) || (Hero.Current!=null && Hero.Current.MainView!=null && hit.collider.transform.IsChildOf(Hero.Current.MainView.transform))) continue;
                    best=Mathf.Min(best,hit.distance);
                }
                if(float.IsInfinity(best)) unsupported++;
                else depth=Mathf.Max(depth,best-3f+.18f);
            }
            footing.transform.localPosition=new Vector3(0,-depth/2,5);
            footing.transform.localScale=new Vector3(5.68f,depth,7.6f);
            Finishes.Refit(footing.GetComponent<Renderer>());
            Physics.SyncTransforms();
            var threshold=root.transform.position-Vector3.up*BuildLift;
            bool grounded=false;
            foreach(var h in Physics.RaycastAll(threshold+Vector3.up,Vector3.down,2.2f,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore)) {
                if(h.collider.transform.IsChildOf(root.transform) || (Hero.Current!=null && Hero.Current.MainView!=null && h.collider.transform.IsChildOf(Hero.Current.MainView.transform))) continue;
                if(h.normal.y>.55f && Mathf.Abs(h.point.y-threshold.y)<.65f) grounded=true;
            }
            LodgePlugin.Log.LogInfo("Exterior return point "+threshold.ToString("F2")+" ground within 0.65 m: "+grounded);
            LodgePlugin.Log.LogInfo("Exterior foundation depth "+depth.ToString("F2")+" m, unsupported terrain probes "+unsupported+"/6.");
        }
        internal void BuildExterior(float lift) {
            BuildLift=lift;
            footing=Box("Stone footing",0,-.4f,5,5.68f,.8f,7.6f,Stone);
            RefitFooting();
            for(int i=0;i<3;i++) {
                float h=lift*(i+1)/3f;
                Box("Threshold stone",0,-lift+h*.5f-.05f,.72f+i*.23f,1.8f,h+.1f,.23f,Stone);
            }
            Box("Sill",0,.006f,1.28f,1.68f,.05f,.35f,Timber);
            Shell(2.78f,1.34f,8.72f,true);
            Finishes.Seal();
            LoadOpenings(true);
        }
        internal void BuildRoom() {
            Shell(4f,0,10f,false);
            Box("Ground floor",0,-.10f,5,8.12f,.2f,10.14f,Floor);
            // Provide storage on entry even when the native chest prefab is unavailable.
            var chest=Box("Lodge stash",2.56f,.43f,1.06f,1.60f,.86f,.88f,Floor,false);
            furniture.stashFallback.Add(chest);
            foreach(float x in new[]{2.00f,3.12f})
                furniture.stashFallback.Add(Box("Chest band",x,.436f,1.06f,.078f,.875f,.90f,Iron,false));
            // Four contiguous rectangles cover the footprint around a 1.34 m stairwell.
            const float stair=2.64f, start=2.85f, end=7.25f, left=1.78f, right=3.50f;
            FloorRect(-4,left,0,10); FloorRect(right,4,0,10);
            FloorRect(left,right,0,start-.45f); FloorRect(left,right,end,10);
            const int steps=17;
            for(int i=0;i<steps;i++) {
                float run=(end-start)/steps;
                Box("Open stair tread",stair,Deck*(i+1)/steps-.06f,start+(i+.5f)*run,1.08f,.12f,run+.012f,Floor,false);
            }
            var foot=new Vector3(stair,0,start); var top=new Vector3(stair,Deck,end);
            Quaternion angle=Quaternion.LookRotation(top-foot);
            var mid=(foot+top)*.5f;
            var ramp=new GameObject("Stair walking surface"); ramp.transform.SetParent(root.transform,false);
            ramp.transform.localRotation=angle; ramp.transform.localPosition=mid-angle*Vector3.up*.065f;
            ramp.AddComponent<BoxCollider>().size=new Vector3(1.10f,.13f,(top-foot).magnitude+.05f);
            foreach(float side in new[]{-.54f,.54f}) {
                var stringer=Box("Stair stringer",stair+side,mid.y-.1f,mid.z,.10f,.18f,(top-foot).magnitude,Timber,false);
                stringer.transform.localRotation=angle;
            }
            foreach(float z in new[]{1.47f,2.13f})
                foreach(int sign in new[]{-1,1})
                    Box("Cask cradle", -3.12f,Deck+.32f,z,.11f,.87f,.13f,Floor,false)
                        .transform.localRotation=Quaternion.Euler(0,0,sign*47);
            foreach(float x in new[]{-.78f,.48f})
                Box("Hearth trivet leg",x,.27f,5.37f,.055f,.54f,.44f,Iron,false);
            foreach(float z in new[]{5.23f,5.51f})
                Box("Hearth trivet",-.15f,.54f,z,1.32f,.055f,.06f,Iron,false);
            LightAt(0,1.35f,4.8f,8f,1050f,new Color(1,.58f,.31f));
            LightAt(-1.6f,2.15f,8.8f,4.0f,160f,new Color(1,.72f,.46f));
            LightAt(-.35f,Deck+1.2f,8.4f,5f,190f,new Color(1,.68f,.41f));
            foreach(var band in furniture.stashFallback)
                if(band!=chest) band.transform.SetParent(chest.transform,true);
            Transform cask=Group("Attic cask",-3.12f,Deck,1.8f);
            Transform hearth=Group("Cooking hearth",-.15f,0,4.96f);
            for(int i=root.transform.childCount-1;i>=0;i--) {
                var child=root.transform.GetChild(i);
                if(child.name=="Cask cradle") child.SetParent(cask,true);
                else if(child.name.StartsWith("Hearth trivet",StringComparison.Ordinal) ||
                    (child.name=="Warm point light" && Mathf.Abs(child.localPosition.z-4.8f)<.01f))
                    child.SetParent(hearth,true);
            }
            furniture.cask=cask; furniture.hearth=hearth;
            Finishes.Seal();
            Editor.RegisterShell();
            furniture.BuildStash(chest);
            LoadOpenings(false);
            Physics.SyncTransforms();
        }
        Transform Group(string name,float x,float y,float z) {
            var g=new GameObject(name); g.transform.SetParent(root.transform,false); g.transform.localPosition=new Vector3(x,y,z);
            return g.transform;
        }
        void FloorRect(float x0,float x1,float z0,float z1) {
            Box("Attic floor",(x0+x1)/2,Deck-.09f,(z0+z1)/2,x1-x0,.18f,z1-z0,Floor);
        }
        void Shell(float half,float front,float back,bool exterior) {
            const float eave=6.24f, ridge=8.32f;
            float length=back-front, center=(front+back)/2;
            foreach(int sign in new[]{-1,1}) {
                SideWindow(sign*half,front,back,eave,exterior);
                float width=half-.73f;
                Box("Front wall",sign*(.73f+width/2),eave/2,front,width,eave,.16f,exterior ? Cladding : Wood);
                foreach(float z in new[]{front,center,back})
                    Box("Upright",sign*(half-.065f),eave/2,z,.21f,eave,.22f,Timber);
                float run=half+(exterior ? .65f : .12f), rise=(ridge-eave)*run/half;
                var roof=Box("Raftered roof",sign*run/2,ridge-rise/2,center,
                    Mathf.Sqrt(run*run+rise*rise),.24f,length+(exterior ? 1.15f : .26f),exterior ? Snow : Floor);
                roof.transform.localRotation=Quaternion.Euler(0,0,-sign*Mathf.Atan2(rise,run)*Mathf.Rad2Deg);
            }
            Box("Rear wall",0,eave/2,back,2*half,eave,.16f,exterior ? Cladding : Wood);
            float opening=exterior ? 2.615f : 2.48f;
            Box("Lintel",0,(eave+opening)/2,front,1.46f,eave-opening,.16f,exterior ? Cladding : Wood);
            foreach(float z in new[]{front,back}) Gable(half,z,eave,ridge,exterior);
            if(exterior) {
                foreach(int side in new[]{-1,1}) {
                    Box("Carved jamb",side*.84f,1.47f,front-.10f,.19f,2.94f,.22f,Timber,false);
                    Box("Wall plate",side*half,eave-.10f,center,.27f,.25f,length+.45f,Timber,false);
                    Box("Wall rail",side*half,3.5f,center,.25f,.18f,length,Beam,false);
                }
                Box("Door head",0,2.72f,front-.10f,1.95f,.21f,.22f,Timber,false);
            }
            float leafHeight=exterior ? 2.567f : 2.47f;
            var door=Box("Oak door",0,leafHeight*.5f+(exterior ? .03f : 0),front,exterior ? 1.444f : 1.46f,leafHeight,.19f,exterior ? Wood : Timber);
            // Latch and straps have no colliders, so aiming at them still selects the door.
            float face=front+(exterior ? -.11f : .11f);
            foreach(float y in new[]{.42f,1.74f}) {
                var strap=Box("Hinge strap",0,y,face,1.36f,.075f,.052f,Iron,false);
                if(exterior) strap.transform.SetParent(door.transform,true);
            }
            NativeOpenings(exterior);

            LodgeUse.Bind(door,exterior ? "Giant Nest Lodge" : "Giant Nest",
                exterior ? "Enter" : "Leave",delegate(Hero hero){LodgePlugin.Instance.ThroughDoor(hero,exterior);});
        }
        void SideWindow(float x,float front,float back,float height,bool outside) {
            var wall=outside ? Cladding : Wood;
            float z=Mathf.Lerp(front,back,.35f), lo=1.52f, hi=2.42f;
            float a=z-.58f, b=z+.58f;
            Box("Wall bay",x,height/2,(front+a)/2,.16f,height,a-front,wall);
            Box("Wall bay",x,height/2,(back+b)/2,.16f,height,back-b,wall);
            Box("Under window",x,lo/2,z,.16f,lo,b-a,wall);
            Box("Above window",x,(hi+height)/2,z,.16f,height-hi,b-a,wall);
            // Closed winter shutters conceal the separate scene behind the window.
            
            for(int i=0;i<8;i++) {
                float width=(b-a)/8f;
                var board=Box("Shutter board",x,(lo+hi)/2,a+width*(i+.5f),.09f,hi-lo,width-.006f,Wood);
                winterShutters.Add(board);
            }
            foreach(float y in new[]{lo+.20f,hi-.20f}) {
                var strap=Box("Shutter strap",x,y,z,.115f,.045f,b-a,Iron,false);
                winterShutters.Add(strap);
            }
            foreach(float y in new[]{lo,hi})
            {
                var sill=Box("Window sill",x,y,z,.28f,.1f,b-a+.16f,Timber,false);
                if(!outside) winterShutters.Add(sill);
            }
            foreach(float post in new[]{a,z,b}) {
                var casement=Box("Casement",x,(lo+hi)/2,post,.20f,hi-lo,.065f,Timber,false);
                if(!outside || post==z) winterShutters.Add(casement);
            }
        }
        void Gable(float half,float z,float eave,float ridge,bool exterior) {
            var g=new GameObject("Boarded gable"); g.transform.SetParent(root.transform,false);
            var mesh=new Mesh();
            var vertices=new Vector3[6];
            for(int side=0;side<2;side++) {
                float face=z+(side==0 ? -.08f : .08f);
                vertices[3*side]=new Vector3(-half,eave,face);
                vertices[3*side+1]=new Vector3(half,eave,face);
                vertices[3*side+2]=new Vector3(0,ridge,face);
            }
            mesh.vertices=vertices;
            mesh.uv=new[]{Vector2.zero,new Vector2(2,0),new Vector2(1,1),Vector2.zero,new Vector2(2,0),new Vector2(1,1)};
            if(exterior) { var uv=new Vector2[6]; for(int i=0;i<6;i++) uv[i]=new Vector2(vertices[i].x,vertices[i].y)/LodgeFinishes.TileMetres; mesh.uv=uv; }
            mesh.triangles=new[]{0,2,1,3,4,5}; mesh.RecalculateNormals(); mesh.RecalculateTangents();
            g.AddComponent<MeshFilter>().sharedMesh=mesh; generated.Add(mesh);
            var renderer=g.AddComponent<MeshRenderer>(); renderer.enabled=false;
            var mat=exterior ? Cladding : Wood;
            art.Get<Material>(mat[0],mat[1],delegate(Material m){if(renderer){renderer.sharedMaterial=m;renderer.enabled=true;if(Editor)Editor.AuthoredMaterial(renderer);Finishes.Authored(renderer,m);}});
        }
        readonly System.Collections.Generic.List<Mesh> generated=new System.Collections.Generic.List<Mesh>();
        static string[] Cladding { get { return Wood; } }
        static readonly string[] Timber={"5bebfe06640e4a64ea80edaf557816b2","Mat_Arch_Forlorn_Pillar_Wooden_01_A"};
        static readonly string[] Beam={"49d3cf399debca640a05d61c9aa2660b","Mat_WoodenBeams_01"};
        static readonly string[] Wood={"125fd06f1d1b9fb418941ff52c83583e","Mat_HoS_WoodenWall"};
        static readonly string[] Floor={"3e4d18e1b6ed2cc45b364850239d7eb3","Mat_HoS_WoodenFloor"};
        static readonly string[] Stone={"3fb3b0a69b609f8408be9da2fc69de78","Mat_Arch_Forlorn_Wall_Stone_01_Snow"};
        static readonly string[] Snow={"de7399bd5c3ab024f92b90c64835eb10","Mat_Thatch_01_Snow"};
        static readonly string[] Iron={"b0dc536f92addfd45a61547850e8909e","Mat_Resources_Iron_01"};
        GameObject Box(string name,float x,float y,float z,float w,float h,float d,string[] material,bool solid=true) {
            var g=GameObject.CreatePrimitive(PrimitiveType.Cube);
            g.name=name; g.transform.SetParent(root.transform,false);
            g.transform.localPosition=new Vector3(x,y,z); g.transform.localScale=new Vector3(w,h,d);
            g.GetComponent<Collider>().enabled=solid;
            var r=g.GetComponent<MeshRenderer>(); r.enabled=false;
            if(LodgeFinishes.Structural(name)) {
                bool mapped=!Editor || name=="Raftered roof";
                var copy=mapped ? Finishes.MapCube(g,w,h,d,material==Timber || material==Beam) : Object.Instantiate(g.GetComponent<MeshFilter>().sharedMesh);
                g.GetComponent<MeshFilter>().sharedMesh=copy;
                generated.Add(copy);
            }
            art.Get<Material>(material[0],material[1],delegate(Material m) {
                if (r) { r.sharedMaterial=m; r.enabled=true; if(Editor)Editor.AuthoredMaterial(r); Finishes.Authored(r,m); }
            });
            return g;
        }
        void LightAt(float x,float y,float z,float range,float lumens,Color color) {
            var obj=new GameObject("Warm point light"); obj.transform.SetParent(root.transform,false);
            obj.transform.localPosition=new Vector3(x,y,z);
            var light=obj.AddComponent<Light>(); light.type=LightType.Point;
            if (!obj.GetComponent<UnityEngine.Rendering.HighDefinition.HDAdditionalLightData>())
                obj.AddComponent<UnityEngine.Rendering.HighDefinition.HDAdditionalLightData>();
            light.range=range; light.color=color; light.lightUnit=UnityEngine.Rendering.LightUnit.Lumen;
            light.intensity=lumens; light.shadows=LightShadows.Soft;
        }
        public void Dispose() {
            disposed=true; Models.Dispose();
            furniture.Dispose();
            if (root) { root.SetActive(false); Object.Destroy(root); }
            foreach(var mesh in generated) Object.Destroy(mesh);
            textures.Dispose();
            art.Dispose();
        }
    }
}
