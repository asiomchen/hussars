using System;
using System.IO;
using System.Linq;
using Hussars.Formats;
using Xunit;

namespace Hussars.Tests
{
    /// <summary>.acl parsing on a tiny synthetic file written for this test (both item layouts, inherited walk step).</summary>
    public sealed class AclReaderTests : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "hussars-acl-" + Guid.NewGuid().ToString("N"));

        public void Dispose()
        {
            if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
        }

        /// <summary>The cycles of this fixture: a walk loop with an inherited step, and a transition with a track-point item.</summary>
        internal const string Acl = @"
section.begin
   [*] : struct.begin
      Name = walk
      From = walk
      Options : struct.begin
         acoSkipActions = True
      struct.end
      global : struct.begin {refurl=.\data\animations\ref\speed.acl; refkey=.testwalk}
         Action = actTrackPoint
         TrackPointIdleName = idle
      struct.end
      items[*] : struct.begin
         Action = actAnimation
         AnimationName = walkclip
         NumberCycle = 1
      struct.end
   struct.end
   [*] : struct.begin
      Name = idle
      From = walk
      items : struct.begin
         [*] : struct.begin
            Action = actTrackPoint
            TrackPointMoveStep = 0.5
            TrackPointMode = mmNone
         struct.end
         [*] : struct.begin
            Action = actExecuteState
            ExecuteStateName = OnAclAnimationEnd
         struct.end
      struct.end
   struct.end
section.end
";

        internal const string Speed = @"
section.begin
   testwalk : struct.begin
      TrackPointMoveStep = 0.03
      TrackPointTurnStep = 11.125
   struct.end
section.end
";

        [Fact]
        public void ReadsCyclesItemsAndInheritedGlobal()
        {
            Directory.CreateDirectory(Path.Combine(_root, "data/animations/ref"));
            File.WriteAllText(Path.Combine(_root, "data/animations/x.acl"), Acl);
            File.WriteAllText(Path.Combine(_root, "data/animations/ref/speed.acl"), Speed);

            var cycles = AclReader.Read(new StructText(_root), @".\data\animations\x.acl");

            Assert.Equal(new[] { "walk", "idle" }, cycles.Select(c => c.Name));
            var walk = cycles[0];
            Assert.True(walk.IsLoop);
            Assert.Equal(0.03, walk.MoveStep);
            Assert.Equal(11.125, walk.TurnStep);
            Assert.Equal("idle", walk.IdleName);
            Assert.Equal("True", walk.Options["acoSkipActions"]);
            Assert.Equal("walkclip", walk.Items.Single().AnimationName);
            Assert.Equal(1, walk.Items.Single().NumberCycle);
            Assert.Same(walk, AclReader.WalkLoop(cycles));

            var idle = cycles[1];
            Assert.False(idle.IsLoop);
            Assert.Null(idle.MoveStep);
            Assert.Equal(new[] { "actTrackPoint", "actExecuteState" }, idle.Items.Select(i => i.Action));
            Assert.Equal(0.5, idle.Items[0].MoveStep);
            Assert.Equal("OnAclAnimationEnd", idle.Items[1].ExecuteStateName);
        }

        [Fact]
        public void MissingFileGivesNoCycles()
        {
            Assert.Empty(AclReader.Read(new StructText(_root), @".\data\none.acl"));
            Assert.Null(AclReader.WalkLoop(Array.Empty<AclCycle>()));
        }
    }
}
