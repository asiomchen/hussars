#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using Hussars.Formats;
using Hussars.Importer;

namespace Hussars.Game.Cameras
{
    /// <summary>Overlays the game's data/cameras/camera.cfg onto our camera settings. Keys used: see docs/camera.md.</summary>
    public static class RtsCameraConfig
    {
        private const string CameraCfg = @".\data\cameras\camera.cfg";
        private const float ShippedMoveVelocity = 0.125f, ShippedRotationVelocity = 0.05f;

        /// <summary>Overlays the install's camera.cfg onto <paramref name="s"/> (unchanged if there is no install or file). Reads only.</summary>
        public static void Load(RtsCameraSettings s, GameInstall? install = null, List<string>? problems = null)
        {
            install ??= InstallLocator.Find();
            if (install == null) return;
            var sections = new StructText(install.Root, problems).Sections(CameraCfg);
            if (sections.Count > 0) Apply(sections[0], s);
        }

        public static void Apply(StructSection cfg, RtsCameraSettings s)
        {
            var near = Num(cfg, "RestrictInfo.SphereHeightMin");
            var far = Num(cfg, "RestrictInfo.SphereHeight");
            if (near > 0 && far > near) { s.MinDistance = near.Value; s.MaxDistance = far.Value; }

            // Pitch: the shipped file pins -32 degrees at every height. Use it only if near and far differ.
            var pn = Num(cfg, "FreeRotationInfo.MinHeightMinAngle");
            var pf = Num(cfg, "FreeRotationInfo.MaxHeightMinAngle");
            if (pn != null && pf != null && Math.Abs(pn.Value - pf.Value) > 0.5f)
            {
                s.PitchNear = Math.Abs(pn.Value);
                s.PitchFar = Math.Abs(pf.Value);
            }

            // Speeds are scaled by their ratio to the shipped values, so an unmodified file gives our defaults.
            var move = Num(cfg, "ElasticInfo.MoveVelocity");
            if (move > 0) s.KeyPanSpeed *= Math.Min(4, Math.Max(0.25f, move.Value / ShippedMoveVelocity));
            var rot = Num(cfg, "ElasticInfo.RotationVelocity");
            if (rot > 0) s.KeyYawSpeed *= Math.Min(4, Math.Max(0.25f, rot.Value / ShippedRotationVelocity));
        }

        private static float? Num(StructSection cfg, string key) =>
            float.TryParse(cfg.Get(key), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;
    }
}
