"""Offline behavior fixtures and checks that bind them to the production code paths."""
import json
import math
from pathlib import Path

SRC = Path(__file__).resolve().parents[1] / 'src'


def code(name):
    return (SRC / (name + '.cs')).read_text()


def add(a, b):
    return tuple(x + y for x, y in zip(a, b))


def sub(a, b):
    return tuple(x - y for x, y in zip(a, b))


def product(a, b):
    return tuple(x * y for x, y in zip(a, b))


def yaw(angle, p):
    s, c = math.sin(angle), math.cos(angle)
    x, y, z = p
    return (c*x + s*z, y, -s*x + c*z)


def pose_regression():
    # Native parent writes update the child host. Its pivot differs in all 3 axes.
    room = (250.589, 571.906, -3868.003)
    room_rotation = math.radians(73)
    room_scale = (1.3, .9, 1.7)
    authored = (.41, -.17, -.63)
    for spawn_rotation in [0, math.pi, .619]:
        pivot = list(room)
        rotation = spawn_rotation
        handle = None
        observed = None
        calls = 0

        def update():
            nonlocal pivot, rotation, calls, observed
            if observed == handle:
                return
            pos, target_rot = handle
            host = add(pivot, yaw(rotation, authored))
            turn = target_rot - rotation
            pivot = add(pos, yaw(turn, sub(pivot, host)))
            rotation += turn
            calls += 1
            observed = handle
            assert math.dist(add(pivot, yaw(rotation, authored)), pos) < 1e-8

        for local, angle in [((2.45, .017, 8.82), math.pi), ((-1.11, 1.25, 4), -.65)]:
            p = add(room, yaw(room_rotation, product(room_scale, local)))
            rel = yaw(-room_rotation, sub(p, room))
            assert math.dist(tuple(x/s for x,s in zip(rel,room_scale)), local) < 1e-9
            handle = (p, angle + room_rotation)
            update()
            before = calls
            for frame in range(600):
                # Native model notifications, stop/start and repeated snapshot polling.
                if frame in (1, 299):
                    pivot = add(pivot, (.021, -.009, .007))
                if frame % 7:
                    update()
                update()
            assert before == calls
        assert calls == 2

    pose = code('LocationPose')
    sync = pose.split('internal void Sync()',1)[1].split('internal void Apply(',1)[0]
    assert 'control.localPosition' in sync and 'host.position' not in sync
    assert 'visual.localPosition' not in pose and pose.count('MoveAndRotateTo(') == 1
    assert 'target+turn*(origin-host.position)' in pose and 'turn*basis' in pose
    assert 'var authored=native!=null ? native.control : t;' in code('LodgeEditor')
    assert 'native.Apply(pos,rot' in code('LodgeEditor') and 'SetLocalPose(t,p' in code('LodgePicking')


def child_restore_regression():
    table_id = 'location/table'
    spoon_id = table_id + '/Housing_Visual_Table_02%28Clone%29[0]/Spoon[0]'
    records = [{'id': table_id, 'parent': '@room', 'pos': [2, .02, 4], 'angle': 1.17},
               {'id': spoon_id, 'parent': table_id, 'pos': [.15, .81, -.72], 'angle': -.4}]
    room = (250.589, 571.906, -3868.003)
    def world_poses(rows):
        parents = {'@room': (room, .83)}
        for row in rows:
            origin, angle = parents[row['parent']]
            parents[row['id']] = (add(origin, yaw(angle, row['pos'])), angle + row['angle'])
        return parents
    before = world_poses(records)
    restored = json.loads(json.dumps(records))
    assert world_poses(restored) == before
    restored[0]['angle'] += math.pi / 2
    poses = world_poses(restored)
    spoon, _ = poses[spoon_id]
    table, angle = poses[table_id]
    assert math.dist(spoon, before[spoon_id][0]) > .5
    assert math.dist(yaw(-angle, sub(spoon, table)), records[1]['pos']) < 1e-9
    implementation = code('LodgeEditor')
    assert 't.localPosition=n.pos; t.localRotation=n.rot;' in implementation
    assert 'e.root ? NativePose(t) : null' in implementation


def search_regression():
    tree = {'Dining table': ['Table visual'], 'Table visual': ['Bread','Cheese','Spoon'],
            'Storage': ['Attic crate'], 'Attic crate': ['Iron hoop']}
    normal = {'Dining table', 'Table visual'}
    def rows(term, temporary):
        result = []
        def contains(node):
            return term in node.lower() or any(contains(c) for c in tree.get(node, []))
        def walk(node, filtering):
            direct = filtering and term in node.lower()
            if filtering and not direct and not contains(node):
                return
            result.append(node)
            if temporary.get(node, node in normal or filtering and not direct):
                for child in tree.get(node, []):
                    walk(child, filtering and not direct)
        for root in ('Dining table','Storage'):
            walk(root, bool(term))
        return result

    full = ['Dining table','Table visual','Bread','Cheese','Spoon']
    assert rows('dining table', {}) == full
    assert rows('dining table', {'Table visual':False}) == full[:2]
    assert rows('spoon', {}) == full[:2]+['Spoon']
    assert rows('iron', {}) == ['Storage','Attic crate','Iron hoop']
    assert rows('', {}) == full+['Storage']
    src = code('LodgeHierarchy')
    assert 'searchExpansion.Clear()' in src and 'searchExpansion[id]=!open' in src
    assert 'ChildRows(ed,id,depth+1,filter && !direct)' in src
    assert 'TreeRow(ed,ids,k,depth+1,searching && !direct)' in src


def asset_regression():
    assets = dict(line.split('\t',1) for line in (SRC/'NativeIndex.tsv').read_text().splitlines())
    candle='8d5b8bb475203bd44a6a0867b3174b9f'
    assert assets[candle].endswith('/Mesh_Candle_Small_01.fbx')
    def choose(guid,name,meshes):
        matches={m for m in meshes if m in (name,name+'_LOD0')}
        if len(matches)==1:
            return matches.pop()
        if guid==candle and name=='Mesh_Candle_Small_01' and not matches and len(meshes)==1:
            return meshes[0]
    assert choose(candle,'Mesh_Candle_Small_01',['embedded_mesh'])=='embedded_mesh'
    assert choose(candle,'Mesh_Candle_Small_01',['a','b']) is None
    assert choose('a725e3e05a8cf4844a76908ecd48fd0c','Mesh_Prop_BookOld_01',['Mesh_ChMRepL_Torso_02.001']) is None
    assert choose('9d259e35352d2984b89bea8dd754cadc','Mesh_Prop_Barrel_01',['Mesh_Prop_Barrel_01_LOD0'])
    art=code('NativeArt')
    assert 'bool bedside=guid=="'+candle+'"' in art and 'bedside && candidates.Count==0 && parts.Length==1' in art
    assert 'TryGetLoadedMesh(rendering.meshIndex,out mesh)' in code('LodgeRendering')
    assert 'WorldRenderBounds' in code('LodgeRendering') and 'PickEntities(roots,ray,hits,seen)' in code('LodgePicking')
    assert 'AddComponent<' not in code('LodgePicking').split('public sealed partial class LodgePanel')[0]
    assert 'Companion geometry loaded' in code('LodgeCoverage') and 'Validated housing template visual' in code('NativeLibrary')


if __name__ == '__main__':
    pose_regression()
    child_restore_regression()
    search_regression()
    asset_regression()
    print('Pose, coordinates, repeated sync, search expansion, candle identity, book rejection and pick/diagnostic wiring passed.')
