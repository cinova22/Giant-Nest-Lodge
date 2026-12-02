using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Awaken.ECS.DrakeRenderer.Authoring;

namespace GiantNestLodge {
    // Only installed on approved user decorations. A group is a transform, never a physics hull.
    internal sealed class LodgePhysicsPart : MonoBehaviour {}
    internal sealed class LodgeCollision : MonoBehaviour {
        readonly List<Collider> solids=new List<Collider>();
        readonly List<Mesh> copies=new List<Mesh>();
        internal bool Solid {get;private set;}
        bool native;
        int pending;
        string issue="";
        internal string Status {
            get {
                return (solids.Count==0 && pending==0 ? "Unavailable" : Solid ? "Enabled" : "Disabled")+" · "+(native ? "native" : "mesh collision")+" · "+solids.Count+" shapes"+
                    (pending>0 ? " · loading "+pending : "")+(issue.Length>0 ? " · Warning: "+issue : "");
            }
        }
        internal void SetSolid(bool value) {
            Solid=value;
            foreach(var c in solids) if(c) c.enabled=value;
            Physics.SyncTransforms();
        }
        void OnDestroy() { foreach(var copy in copies) if(copy) Destroy(copy); }
        void Warn(string why) {
            if(issue==why) return;
            issue=why; LodgePlugin.Log.LogWarning("Collision on "+name+": "+why);
        }
        bool Included(Transform t) {
            for(;t && t!=transform;t=t.parent) if(!t.gameObject.activeSelf) return false;
            return true;
        }
        internal void Build(NativeModels models) {
            Solid=true;
            foreach(var c in GetComponentsInChildren<Collider>(true))
                if(c.enabled && !c.isTrigger && Included(c.transform) && !c.CompareTag("InteractionObject")) solids.Add(c);
            native=solids.Count>0;
            if(native) return;
            Bounds b;
            if(NativeBounds.Local(transform,out b)) {
                var size=Vector3.Scale(b.size,transform.lossyScale);
                Solid=Mathf.Max(Mathf.Abs(size.x),Mathf.Abs(size.y),Mathf.Abs(size.z))>=.20f;
            }
            var lower=new HashSet<Renderer>();
            foreach(var group in GetComponentsInChildren<LODGroup>(true)) {
                var lods=group.GetLODs();
                for(int i=1;i<lods.Length;i++) foreach(var r in lods[i].renderers) lower.Add(r);
                if(lods.Length>0) foreach(var r in lods[0].renderers) lower.Remove(r);
            }
            var visited=new HashSet<Transform>();
            foreach(var f in GetComponentsInChildren<MeshFilter>(true)) {
                var renderer=f.GetComponent<MeshRenderer>();
                if(!renderer || !renderer.enabled || lower.Contains(renderer) || !Included(f.transform) || !f.sharedMesh) continue;
                visited.Add(f.transform); BuildPart(f.transform,f.sharedMesh,Matrix4x4.identity);
            }
            foreach(var d in GetComponentsInChildren<DrakeMeshRenderer>(true)) {
                if(visited.Contains(d.transform) || !Included(d.transform) || (d.LodMask>0 && (d.LodMask&1)==0) || d.MeshReference==null) continue;
                Transform part=d.transform;
                Matrix4x4 world=d.LocalToWorld;
                var offset=part.worldToLocalMatrix*world;
                pending++;
                models.Try<Mesh>(Convert.ToString(d.MeshReference.RuntimeKey),delegate(Mesh m){
                    if(!this || !part) return;
                    pending--; if(m) BuildPart(part,m,offset); else Warn("Drake mesh unavailable.");
                });
            }
            if(visited.Count==0 && pending==0 && solids.Count==0 && issue.Length==0) Warn("No supported static mesh.");
        }
        void BuildPart(Transform part,Mesh mesh,Matrix4x4 offset) {
            bool scheduled=false;
            try {
                if(part.GetComponentInParent<Rigidbody>() || mesh.vertexCount>100000) {Warn("Dynamic body or mesh exceeds the static collision budget.");return;}
                int count=0;
                for(int i=0;i<mesh.subMeshCount;i++) {
                    if(mesh.GetTopology(i)!=MeshTopology.Triangles) {Warn("Non-triangle mesh.");return;}
                    count=checked(count+(int)mesh.GetIndexCount(i));
                }
                if(count<3 || count>300000) {Warn("Triangle budget exceeded or empty mesh.");return;}
                if(mesh.isReadable && offset.isIdentity) { Attach(part,mesh);return; }
                if(mesh.isReadable) { Cook(part,mesh.vertices,mesh.triangles,offset);return; }
                pending++;scheduled=true;
                ReadPositions(mesh,delegate(Vector3[] points,int[] tris){
                    if(!this || !part) return;
                    Cook(part,points,tris,offset);pending--;
                },delegate(string why){if(this){pending--;Warn(why);}});
            } catch(Exception ex) {if(scheduled) pending--;Warn(ex.Message);}
        }
        // Collision only needs position and triangle indices. The art extraction recipe
        // has a stricter packed normal/tangent/UV signature and remains independent.
        internal static void ReadPositions(Mesh mesh,Action<Vector3[],int[]> done,Action<string> fail) {
            if(!SystemInfo.supportsAsyncGPUReadback || !mesh.HasVertexAttribute(VertexAttribute.Position)) {
                fail("Position buffer unavailable.");return;
            }
            const VertexAttribute position=VertexAttribute.Position;
            var format=mesh.GetVertexAttributeFormat(position);
            bool half=format==VertexAttributeFormat.Float16;
            int width=half ? 2 : 4;
            int stream=mesh.GetVertexAttributeStream(position), stride=mesh.GetVertexBufferStride(stream);
            int offset=mesh.GetVertexAttributeOffset(position);
            if((!half && format!=VertexAttributeFormat.Float32) || mesh.GetVertexAttributeDimension(position)<3 ||
                offset+width*3>stride || (long)mesh.vertexCount*stride>16000000) {fail("Unsupported position buffer.");return;}
            var parts=new SubMeshDescriptor[mesh.subMeshCount]; int end=0;
            for(int i=0;i<parts.Length;i++) {
                parts[i]=mesh.GetSubMesh(i);
                end=Math.Max(end,checked(parts[i].indexStart+parts[i].indexCount));
            }
            if(end>600000 || end<3) {fail("Sparse index buffer exceeds collision budget.");return;}
            int indexWidth=mesh.indexFormat==IndexFormat.UInt16 ? 2 : 4;
            int vertices=mesh.vertexCount;
            NativeGeometry.ReadBuffer(mesh.GetVertexBuffer(stream),checked(vertices*stride),delegate(byte[] data) {
                if(!mesh) {fail("Mesh unloaded during collision readback.");return;}
                var pts=new Vector3[vertices];
                for(int i=0;i<vertices;i++) {
                    int start=i*stride+offset;
                    pts[i]=new Vector3(Coordinate(data,start,half),Coordinate(data,start+width,half),Coordinate(data,start+width*2,half));
                }
                NativeGeometry.ReadBuffer(mesh.GetIndexBuffer(),end*indexWidth,delegate(byte[] bytes) {
                    var tris=new List<int>();
                    foreach(var part in parts) for(int j=0;j<part.indexCount;j++) {
                        int index=(part.indexStart+j)*indexWidth;
                        int vertex=checked(part.baseVertex+(indexWidth==2 ? BitConverter.ToUInt16(bytes,index) : checked((int)BitConverter.ToUInt32(bytes,index))));
                        if(vertex<0 || vertex>=pts.Length) throw new ArgumentException("Collision index out of range.");
                        tris.Add(vertex);
                    }
                    done(pts,tris.ToArray());
                },fail);
            },fail);
        }
        static float Coordinate(byte[] bytes,int index,bool half) {
            float value=half ? Mathf.HalfToFloat(BitConverter.ToUInt16(bytes,index)) : BitConverter.ToSingle(bytes,index);
            if(float.IsNaN(value) || float.IsInfinity(value)) throw new ArgumentException("Nonfinite collision vertex.");
            return value;
        }
        void Cook(Transform part,Vector3[] pts,int[] triangles,Matrix4x4 offset) {
            for(int i=0;i<pts.Length;i++) pts[i]=offset.MultiplyPoint3x4(pts[i]);
            var mesh=new Mesh{name="Lodge decoration collision"};
            copies.Add(mesh);
            if(pts.Length>65535) mesh.indexFormat=UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.vertices=pts; mesh.triangles=triangles; mesh.RecalculateBounds();
            Attach(part,mesh);
        }
        void Attach(Transform part,Mesh mesh) {
            if(!mesh || mesh.bounds.size.sqrMagnitude<1e-8f) {Warn("Empty collision bounds.");return;}
            // Match the layer of the lodge floor. Never change a native renderer or trigger layer.
            var helper=new GameObject("Lodge collision");
            helper.transform.SetParent(part,false);helper.hideFlags=HideFlags.HideInHierarchy;
            helper.AddComponent<LodgePhysicsPart>();
            var shape=helper.AddComponent<MeshCollider>();
            shape.convex=false; shape.sharedMesh=mesh; shape.enabled=Solid; solids.Add(shape);
        }
    }
}
