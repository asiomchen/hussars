#nullable enable
using Hussars.Game.Models;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Rendering;
using Unity.Transforms;
using UnityEngine;
using UnityEngine.Rendering;

namespace Hussars.Game.Rendering
{
    // Why Entities Graphics (and not Graphics.RenderMeshInstanced): the simulation (P5) will be DOTS anyway, culling,
    // batching per (mesh, material) and per-instance data upload are done by the package (a BatchRendererGroup under it),
    // and animation costs the CPU nothing: the vertex shader derives the frame from _Time and the per-instance clip.
    // RenderMeshInstanced would need our own per-frame matrix/property arrays in chunks of 1023.

    /// <summary>Per-instance <c>_Anim</c> of Hussars/Actor: x = first frame, y = frame count, z = phase (frames), w = speed multiplier.</summary>
    [MaterialProperty("_Anim")]
    public struct AnimParams : IComponentData { public float4 Value; }

    /// <summary>Per-instance <c>_PlayerColor</c>: rgb = player colour, a = 1 if the texture alpha is a player-colour mask.</summary>
    [MaterialProperty("_PlayerColor")]
    public struct PlayerColorParam : IComponentData { public float4 Value; }

    public static class UnitInstancing
    {
        /// <summary>
        /// A template entity that renders <paramref name="actor"/> (one mesh and material). Instantiate it for each unit,
        /// then set <see cref="LocalToWorld"/>, <see cref="AnimParams"/> and <see cref="PlayerColorParam"/>.
        /// A rider's horse is a second prototype (<see cref="GpuActor.Attached"/>) with the same transform and clip.
        /// </summary>
        public static Entity CreatePrototype(EntityManager em, GpuActor actor)
        {
            var array = new RenderMeshArray(new[] { actor.Material }, new[] { actor.Mesh });
            var e = em.CreateEntity();
            RenderMeshUtility.AddComponents(e, em, new RenderMeshDescription(ShadowCastingMode.On, receiveShadows: true),
                array, MaterialMeshInfo.FromRenderMeshArrayIndices(0, 0));
            // Park prototype templates far underground: they are live renderable entities, and identity drew them at map centre.
            em.SetComponentData(e, new LocalToWorld { Value = float4x4.TRS(new float3(0, -10000, 0), quaternion.identity, 1f) });
            em.AddComponentData(e, new AnimParams { Value = new float4(0, 1, 0, 1) });
            em.AddComponentData(e, new PlayerColorParam { Value = new float4(1, 1, 1, actor.Material.GetColor("_PlayerColor").a) });
            return e;
        }

        public static float4 Anim(GpuActor actor, string clip, float phaseFrames, float speed = 1f)
        {
            var (start, count) = actor.Clips.TryGetValue(clip, out var c) ? c : (0, 1);
            return new float4(start, count, phaseFrames, speed);
        }
    }
}
