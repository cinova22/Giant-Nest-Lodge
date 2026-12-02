using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using BepInEx;
using Unity.Collections;
using Unity.Entities;
using Unity.Rendering;
using UnityEngine;
using UnityEngine.Rendering;

namespace GiantNestLodge {
    internal static class AssetSurvey {
        const float Radius=12f;
        internal static string Write(Vector3 center) {
            var rows=new SortedSet<string>(StringComparer.Ordinal);
            foreach(var renderer in Resources.FindObjectsOfTypeAll<MeshRenderer>()) {
                if (!Live(renderer) || !Near(renderer.bounds,center)) continue;
                var filter=renderer.GetComponent<MeshFilter>();
                if(!filter || !filter.sharedMesh) continue;
                var names=new List<string>();
                foreach(var m in renderer.sharedMaterials) if(m) names.Add(m.name);
                Add(rows,"Renderer",renderer.gameObject.scene.name,PathOf(renderer.transform),filter.sharedMesh.name,string.Join(", ",names.ToArray()));
            }
            int ecsCount=0;
            try { ecsCount=ReadEntities(center,rows); }
            catch(Exception ex) { LodgePlugin.Log.LogWarning("ECS asset survey: "+ex); }
            foreach(var hit in Physics.OverlapSphere(center,Radius,~0,QueryTriggerInteraction.Collide)) {
                if (!Live(hit)) continue;
                var mesh=hit as MeshCollider;
                Add(rows,"Collider",hit.gameObject.scene.name,PathOf(hit.transform),
                    mesh && mesh.sharedMesh ? mesh.sharedMesh.name : hit.GetType().Name,"");
            }
            if (rows.Count==0) Add(rows,"Diagnostic",UnityEngine.SceneManagement.SceneManager.GetActiveScene().name,
                "No nearby render or collision geometry at "+center,"","");
            string file=Path.Combine(Paths.BepInExRootPath,"GiantNest-assets-"+DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")+".tsv");
            File.WriteAllText(file,"Source\tScene\tHierarchy or entity\tMesh\tMaterials\n"+
                string.Join("\n",new List<string>(rows).ToArray())+"\n",Encoding.UTF8);
            return rows.Count+" rows ("+ecsCount+" entity meshes) in "+file;
        }
        static int ReadEntities(Vector3 center,SortedSet<string> rows) {
            var world=World.DefaultGameObjectInjectionWorld;
            if (world==null || !world.IsCreated) return 0;
            var manager=world.EntityManager;
            var graphics=world.GetExistingSystemManaged<EntitiesGraphicsSystem>();
            int count=0;
            using(var query=manager.CreateEntityQuery(ComponentType.ReadOnly<WorldRenderBounds>(),ComponentType.ReadOnly<MaterialMeshInfo>()))
            using(var entities=query.ToEntityArray(Allocator.TempJob)) {
                foreach(var e in entities) {
                    var b=manager.GetComponentData<WorldRenderBounds>(e).Value;
                    var bounds=new Bounds(new Vector3(b.Center.x,b.Center.y,b.Center.z),
                        new Vector3(b.Extents.x,b.Extents.y,b.Extents.z)*2f);
                    if(!Near(bounds,center)) continue;
                    var info=manager.GetComponentData<MaterialMeshInfo>(e);
                    Mesh mesh=null; Material material=null;
                    bool runtimeMesh=info.Mesh>0 && !info.HasMaterialMeshIndexRange;
                    bool runtimeMaterial=info.Material>0 && !info.HasMaterialMeshIndexRange;
                    if (runtimeMesh && graphics!=null)
                        mesh=graphics.GetMesh(new BatchMeshID {value=(uint)info.Mesh});
                    if (runtimeMaterial && graphics!=null)
                        material=graphics.GetMaterial(new BatchMaterialID {value=(uint)info.Material});
                    if ((!mesh || !material) && manager.HasComponent<RenderMeshArray>(e)) {
                        var array=manager.GetSharedComponentManaged<RenderMeshArray>(e);
                        if (!mesh && !runtimeMesh) mesh=array.GetMesh(info);
                        if (!material && !runtimeMaterial) material=array.GetMaterial(info);
                    }
                    Add(rows,"Entity","",e.ToString(),mesh ? mesh.name : "(unresolved mesh)",material ? material.name : "");
                    count++;
                }
            }
            return count;
        }
        internal static void CheckInterior(Vector3 origin,float deck) {
            var world=World.DefaultGameObjectInjectionWorld;
            if(world==null || !world.IsCreated) return;
            var manager=world.EntityManager;
            using(var query=manager.CreateEntityQuery(ComponentType.ReadOnly<WorldRenderBounds>(),ComponentType.ReadOnly<MaterialMeshInfo>()))
            using(var entities=query.ToEntityArray(Allocator.TempJob)) {
                foreach(var entity in entities) {
                    var b=manager.GetComponentData<WorldRenderBounds>(entity).Value;
                    var center=new Vector3(b.Center.x,b.Center.y,b.Center.z)-origin;
                    if(Mathf.Abs(center.x)>4.3f || center.z<0 || center.z>10 || center.y<0 || center.y>8.5f) continue;
                    float lo=center.y-b.Extents.y,hi=center.y+b.Extents.y;
                    float roof=8.32f-(Mathf.Abs(center.x)+b.Extents.x)*.52f-.13f;
                    if((lo<deck-.19f && hi>deck+.04f) || hi>roof+.04f)
                        LodgePlugin.Log.LogWarning("Inspect entity "+entity+" near "+center.ToString("F2")+" for floor or roof overlap; vertical extent "+lo+" to "+hi);
                }
            }
        }
        static bool Live(Component c) { return c.gameObject.scene.IsValid() && c.gameObject.scene.isLoaded && c.gameObject.activeInHierarchy; }
        static bool Near(Bounds bounds,Vector3 point) { return bounds.SqrDistance(point)<=Radius*Radius; }
        static string PathOf(Transform t) {
            string path=t.name;
            while(t.parent) { t=t.parent; path=t.name+"/"+path; }
            return path;
        }
        static void Add(SortedSet<string> rows,params string[] cells) {
            for(int i=0;i<cells.Length;i++) cells[i]=cells[i].Replace('\t',' ').Replace('\r',' ').Replace('\n',' ');
            rows.Add(string.Join("\t",cells));
        }
    }
}
