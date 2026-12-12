#nullable enable
using System.Collections.Generic;
using System.Linq;
using Hussars.Formats;
using UnityEngine;
using AafClip = Hussars.Formats.AnimationClip;

namespace Hussars.Game.Models
{
    /// <summary>
    /// Plays one .aaf clip of a skinned .oss mesh by posing its bones, interpolating between frames.
    /// </summary>
    public sealed class ClipPlayer : MonoBehaviour
    {
        public const float FramesPerSecond = 32f; // .aaf frames per game-second

        private Vector3[,] _positions = new Vector3[0, 0];   // [bone, frame]
        private Quaternion[,] _rotations = new Quaternion[0, 0];
        private Transform[] _bones = System.Array.Empty<Transform>();
        private List<AafClip> _clips = new List<AafClip>();
        private AafClip? _clip;
        private int _frameCount;

        /// <summary>Seconds since the clip started; advanced in Update while playing.</summary>
        public float Time { get; set; }
        public bool Playing { get; set; } = true;
        public string? ClipName => _clip?.Name;
        public IReadOnlyList<AafClip> Clips => _clips;

        public void Init(OssMesh oss, Transform[] bones, List<AafClip> clips)
        {
            _bones = bones;
            _clips = clips;
            _frameCount = oss.FrameCount;
            _positions = new Vector3[bones.Length, _frameCount];
            _rotations = new Quaternion[bones.Length, _frameCount];
            for (var b = 0; b < bones.Length; b++)
                for (var f = 0; f < _frameCount; f++)
                {
                    var t = oss.Transform(b, f);
                    _positions[b, f] = ModelBuilder.ToUnity(t.Translation);
                    _rotations[b, f] = ModelBuilder.ToUnityInverse(t.Rotation);
                }
            Play(clips.Any(c => c.Name == "walk") ? "walk" : clips.FirstOrDefault()?.Name);
        }

        /// <summary>Selects a clip by name (null: bind pose). Returns false if the mesh has no such clip.</summary>
        public bool Play(string? name)
        {
            _clip = name == null ? null : _clips.FirstOrDefault(c => c.Name == name);
            Time = 0;
            Pose();
            return _clip != null || name == null;
        }

        private void Update()
        {
            if (!Playing) return;
            Time += UnityEngine.Time.deltaTime;
            Pose();
        }

        /// <summary>Applies the pose for <see cref="Time"/> (looping the clip).</summary>
        public void Pose()
        {
            if (_bones.Length == 0) return;
            float frame = 0;
            int loopStart = 0, loopEnd = 0;
            if (_clip != null)
            {
                // Clip ranges are inclusive and may run past the file's frame count; clamp to what exists.
                var start = Mathf.Clamp(_clip.Start, 0, _frameCount - 1);
                var end = Mathf.Clamp(_clip.End, start, _frameCount - 1);
                var length = end - start + 1;
                (loopStart, loopEnd) = (start, end);
                frame = start + Mathf.Repeat(Time * FramesPerSecond, length); // shortcut: 32 fps; units scale it by walkintervalfactor in-game
                if (frame > end) frame = end;
            }
            var f0 = (int)frame;
            var f1 = f0 >= loopEnd ? loopStart : f0 + 1; // the last frame blends back into the first
            var k = frame - f0;
            for (var b = 0; b < _bones.Length; b++)
            {
                _bones[b].localPosition = Vector3.Lerp(_positions[b, f0], _positions[b, f1], k);
                _bones[b].localRotation = Quaternion.Slerp(_rotations[b, f0], _rotations[b, f1], k);
            }
        }
    }
}
