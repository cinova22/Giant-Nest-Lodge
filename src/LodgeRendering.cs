using System;
using System.Collections.Generic;
using System.Reflection;
using Awaken.CommonInterfaces;
using Awaken.ECS.Components;
using Awaken.ECS.Authoring.LinkedEntities;
using Awaken.ECS.DrakeRenderer.Authoring;
using Awaken.ECS.DrakeRenderer.Components;
using Awaken.ECS.Systems;
using HarmonyLib;
using Unity.Collections;
using Unity.Entities;
using Unity.Rendering;
using Unity.Transforms;
using UnityEngine;
using UnityEngine.Jobs;

namespace GiantNestLodge {
    internal static class LodgeRendering {
        static readonly IWithUnityRepresentation.Options Movable=new IWithUnityRepresentation.Options {
            movable=true, linkedLifetime=true, requiresEntitiesAccess=true
        };
        // Use reflection only at the authoring boundary so the Windows Framework compiler
        // can call the game's readonly-byref API as well as Roslyn.
        static readonly MethodInfo MeshOptions=AccessTools.Method(typeof(DrakeMeshRenderer),"SetUnityRepresentation");
        static readonly MethodInfo GroupOptions=AccessTools.Method(typeof(DrakeLodGroup),"SetUnityRepresentation");
        static readonly FieldInfo Transforms=AccessTools.Field(typeof(LinkedTransformSystem),"_transformsArray");
        internal static void Install(Harmony h) {
            if(MeshOptions==null || GroupOptions==null) throw new MissingMethodException("Drake authoring options");
            h.Patch(AccessTools.Method(typeof(DrakeMeshRenderer),"Spawn"),prefix:new HarmonyMethod(typeof(LodgeRendering),"BeforeMesh"));
            h.Patch(AccessTools.Method(typeof(DrakeLodGroup),"Spawn"),prefix:new HarmonyMethod(typeof(LodgeRendering),"BeforeGroup"));
        }
        static void BeforeMesh(DrakeMeshRenderer __instance) {
            if(__instance.gameObject.scene.name==LodgeScene.Name) Configure(__instance);
        }
        static void BeforeGroup(DrakeLodGroup __instance) {
            if(__instance.gameObject.scene.name!=LodgeScene.Name) return;
            GroupOptions.Invoke(__instance,new object[]{Movable});
            // The manager registers grouped children directly, bypassing their standalone Spawn.
            foreach(var child in __instance.Renderers)
                if(child) Configure(child);
        }
        static void Configure(DrakeMeshRenderer mesh) {
            MeshOptions.Invoke(mesh,new object[]{Movable});
            var refs=mesh.MaterialReferences;
            if(refs==null || refs.Length==0) return;
            var slots=mesh.GetComponent<LodgeDrakeSlots>();
            if(slots) return;
            slots=mesh.gameObject.AddComponent<LodgeDrakeSlots>();
            slots.keys=new string[refs.Length];
            for(int i=0;i<refs.Length;i++) slots.keys[i]=refs[i]==null ? "" : Convert.ToString(refs[i].RuntimeKey);
            slots.authored=(string[])slots.keys.Clone();
        }
        internal static void Prepare(GameObject prefab) {
            foreach(var g in prefab.GetComponentsInChildren<DrakeLodGroup>(true)) GroupOptions.Invoke(g,new object[]{Movable});
            foreach(var m in prefab.GetComponentsInChildren<DrakeMeshRenderer>(true)) MeshOptions.Invoke(m,new object[]{Movable});
        }
        // A linked renderer can keep its mesh only in Drake's loading manager.
        // Query on a pick, with live ECS bounds and matrices. Restrict results to
        // authoring transforms under this lodge, including registered native views.
        internal static void PickEntities(List<Transform> roots,Ray ray,List<LodgePicking.Hit> hits,HashSet<Transform> seen) {
            var world=World.DefaultGameObjectInjectionWorld;
            if(world==null || !world.IsCreated || Transforms==null) return;
            var system=world.GetExistingSystemManaged<LinkedTransformSystem>();
            if(system==null || DrakeRendererManager.Instance==null) return;
            var byOwner=new Dictionary<Transform,List<DrakeMeshRenderer>>();
            var visited=new HashSet<DrakeMeshRenderer>();
            foreach(var root in roots) if(root) foreach(var part in root.GetComponentsInChildren<DrakeMeshRenderer>(false)) {
                if(!visited.Add(part)) continue;
                for(var t=part.transform;t;t=t.parent) {
                    List<DrakeMeshRenderer> list;
                    if(!byOwner.TryGetValue(t,out list)) byOwner.Add(t,list=new List<DrakeMeshRenderer>());
                    list.Add(part); if(t==root) break;
                }
            }
            if(visited.Count==0) return;
            var manager=world.EntityManager;manager.CompleteAllTrackedJobs();
            var transforms=(TransformAccessArray)Transforms.GetValue(system);
            if(!transforms.isCreated) return;
            var loading=DrakeRendererManager.Instance.LoadingManager;
            using(var query=manager.CreateEntityQuery(ComponentType.ReadOnly<LinkedTransformIndexComponent>(),
                ComponentType.ReadOnly<LocalToWorld>(),ComponentType.ReadOnly<WorldRenderBounds>(),
                ComponentType.ReadOnly<DrakeMeshMaterialComponent>(),ComponentType.ReadOnly<MaterialMeshInfo>()))
            using(var entities=query.ToEntityArray(Allocator.TempJob)) foreach(var entity in entities) {
                var idx=manager.GetComponentData<LinkedTransformIndexComponent>(entity).index;
                if(idx<0 || idx>=transforms.length) continue;
                var owner=transforms[idx];List<DrakeMeshRenderer> choices;
                if(!owner || !byOwner.TryGetValue(owner,out choices)) continue;
                var b=manager.GetComponentData<WorldRenderBounds>(entity).Value;
                var bounds=new Bounds(new Vector3(b.Center.x,b.Center.y,b.Center.z),new Vector3(b.Extents.x,b.Extents.y,b.Extents.z)*2f);
                float distance;
                if(!bounds.IntersectRay(ray,out distance)) continue;
                var rendering=manager.GetComponentData<DrakeMeshMaterialComponent>(entity);
                Mesh mesh;
                loading.TryGetLoadedMesh(rendering.meshIndex,out mesh);
                Matrix4x4 matrix=manager.GetComponentData<LocalToWorld>(entity).Value;
                Transform part=null;
                if(choices.Count==1) part=choices[0].transform;
                else foreach(var choice in choices) {
                    Matrix4x4 authored=choice.LocalToWorld;
                    float error=0;
                    for(int i=0;i<16;i++) error=Mathf.Max(error,Mathf.Abs(authored[i]-matrix[i]));
                    if(error>.002f) continue;
                    if(part && part!=choice.transform) {part=null;break;}
                    part=choice.transform;
                }
                if(!part || !seen.Add(part)) continue;
                hits.Add(new LodgePicking.Hit{t=part,distance=distance,boundsOnly=true,mesh=mesh,inverse=matrix.inverse});
            }
        }
        // Compare actual rendering entities against the same transform and optional offset that
        // SyncPositionToEntityJob reads. Culling can legitimately leave a linked entity unloaded.
        internal static Dictionary<Transform,SortedSet<string>> Inspect(Dictionary<Transform,string> roots,bool log) {
            var keys=new Dictionary<Transform,SortedSet<string>>();
            var world=World.DefaultGameObjectInjectionWorld;
            if(world==null || !world.IsCreated || Transforms==null) throw new InvalidOperationException("Drake world unavailable");
            var sys=world.GetExistingSystemManaged<LinkedTransformSystem>();
            if(sys==null) throw new InvalidOperationException("LinkedTransformSystem unavailable");
            var manager=world.EntityManager;
            manager.CompleteAllTrackedJobs();
            var transforms=(TransformAccessArray)Transforms.GetValue(sys);
            var linked=new Dictionary<string,int>(); var loaded=new Dictionary<string,int>();
            var errors=new Dictionary<string,float>();
            foreach(var id in roots.Values) { linked[id]=0; loaded[id]=0; errors[id]=0; }
            using(var query=manager.CreateEntityQuery(ComponentType.ReadOnly<LinkedTransformIndexComponent>(),ComponentType.ReadOnly<LocalToWorld>()))
            using(var es=query.ToEntityArray(Allocator.TempJob)) foreach(var entity in es) {
                int index=manager.GetComponentData<LinkedTransformIndexComponent>(entity).index;
                if(index<0 || index>=transforms.length) continue;
                Transform owner=transforms[index]; string id=null;
                for(var t=owner;t;t=t.parent) if(roots.TryGetValue(t,out id)) break;
                if(id==null || !owner) continue;
                linked[id]++;
                if(manager.HasComponent<DrakeMeshMaterialComponent>(entity)) {
                    var slot=manager.GetComponentData<DrakeMeshMaterialComponent>(entity);
                    SortedSet<string> slots;
                    if(!keys.TryGetValue(owner,out slots)) keys.Add(owner,slots=new SortedSet<string>(StringComparer.Ordinal));
                    slots.Add(slot.submesh+"="+DrakeRendererManager.Instance.LoadingManager.GetMaterialKey(slot.materialIndex));
                }
                if(manager.HasComponent<MaterialMeshInfo>(entity)) loaded[id]++;
                Matrix4x4 expected=owner.localToWorldMatrix;
                if(manager.HasComponent<LinkedTransformLocalToWorldOffsetComponent>(entity)) {
                    Matrix4x4 offset=manager.GetComponentData<LinkedTransformLocalToWorldOffsetComponent>(entity).offsetMatrix;
                    expected=expected*offset;
                }
                Matrix4x4 actual=manager.GetComponentData<LocalToWorld>(entity).Value;
                for(int i=0;i<16;i++) errors[id]=Mathf.Max(errors[id],Mathf.Abs(expected[i]-actual[i]));
            }
            if(log) foreach(var pair in roots) LodgePlugin.Log.LogInfo("Layout check "+pair.Value+
                ": linked="+linked[pair.Value]+", with MaterialMeshInfo="+loaded[pair.Value]+
                ", max matrix error="+errors[pair.Value].ToString("G4")+
                ", Unity renderers="+pair.Key.GetComponentsInChildren<Renderer>(true).Length+
                ", colliders="+pair.Key.GetComponentsInChildren<Collider>(true).Length+
                ", lights="+pair.Key.GetComponentsInChildren<Light>(true).Length);
            return keys;
        }
    }
    internal sealed class LodgeDrakeSlots : MonoBehaviour {
        internal string[] authored,keys;
        static readonly FieldInfo Entities=AccessTools.Field(typeof(LinkedEntitiesAccess),"_linkedEntities");
        internal bool Ready() {
            var access=GetComponent<LinkedEntitiesAccess>();
            if(!access || Entities==null) return false;
            object array=Entities.GetValue(access);
            var len=array.GetType().GetProperty("Length");
            return len!=null && Convert.ToInt32(len.GetValue(array,null))>0;
        }
        internal void Assign(string[] replacement) {
            if(authored==null || replacement==null || replacement.Length!=authored.Length)
                throw new InvalidOperationException("Drake material slot count changed on "+name);
            if(GetComponentInParent<SharedLinkedEntitiesLifetime>(true))
                throw new InvalidOperationException("This renderer shares entity ownership with another node");
            var access=GetComponent<LinkedEntitiesAccess>();
            if(!access || !Ready()) throw new InvalidOperationException("Waiting for Drake registration on "+name);
            for(int i=0;i<replacement.Length;i++)
                if(string.IsNullOrEmpty(replacement[i]) || (replacement[i]!=authored[i] && !NativeArt.HasMaterialKey(replacement[i])))
                    throw new InvalidOperationException("Unresolved native Drake material key "+replacement[i]);
            DrakeReplaceMaterialsUtils.ReplaceDrakeMaterials(World.DefaultGameObjectInjectionWorld,access,replacement);
            keys=(string[])replacement.Clone();
        }
    }
}
