using System.Collections.Generic;
using System.Linq;
using ForestCamp.Creatures;
using ForestCamp.Game;
using ForestCamp.Level;
using ForestCamp.Player;
using Godot;

namespace ForestCamp.Tools;

/// <summary>
/// Automated gameplay checks. Run: godot-mono --headless --path . -- --selftest
/// Prints PASS/FAIL lines and exits with code 0 (all passed) or 1.
/// </summary>
public partial class SelfTest : Node
{
    private readonly List<string> _failures = new();

    public override async void _Ready()
    {
        if (System.Array.IndexOf(OS.GetCmdlineUserArgs(), "--selftest") < 0) { QueueFree(); return; }
        try { await Run(); }
        catch (System.Exception e)
        {
            Check(false, "self-test completed without an exception: " + e.Message);
            GD.PrintErr(e);
            Finish();
        }
    }

    private async System.Threading.Tasks.Task Run()
    {
        await Frames(10);
        var level = GetTree().CurrentScene as LevelBuilder;
        var player = level?.Player;
        var gm = GameManager.Instance;
        Check(player != null && gm != null, "level builds a player and game manager");
        if (player == null || gm == null) { Finish(); return; }
        if (gm.State != GameState.Playing) gm.StartGame();

        // Keep the camp safe while the test teleports between interaction checks.
        foreach (var creature in level.Creatures) creature.SetPhysicsProcess(false);

        Check(level.Creatures.Count == 4, "all four creatures are configured");
        Check(GetTree().GetNodesInGroup("keys").Count == 4, "four keys are placed");
        Check(GetTree().GetNodesInGroup("batteries").Count == 4, "four batteries are placed");
        Check(GetTree().GetNodesInGroup("doors").Count == 3, "all three cabin doors are interactive");
        Check(level.Navigation?.NavigationMesh?.GetPolygonCount() > 0,
            $"runtime navmesh exists ({level.Navigation?.NavigationMesh?.GetPolygonCount() ?? 0} polygons)");
        var deck = ModelUtil.FindAll<MeshInstance3D>(level.GetNode<Node3D>("Pier"))
            .FirstOrDefault(m => m.Name.ToString().Replace(".", "_").StartsWith("Cube_001"));
        float deckY = deck == null ? float.NaN : ModelUtil.WorldBounds(deck).End.Y;
        Check(deck != null && Mathf.Abs(deckY - (Layout.WaterLevel + LevelBuilder.PierDeckAboveWater)) < 0.03f,
            $"dock deck sits just above the water (y {deckY:F2}, target {Layout.WaterLevel + LevelBuilder.PierDeckAboveWater:F2})");
        if (deck != null)
        {
            // The shore end of the deck must rest on the bank, not stop over water.
            var b = ModelUtil.WorldBounds(deck);
            float landX = b.End.X - 0.3f;
            float bank = Terrain.SampleHeight(landX, b.GetCenter().Z);
            Check(bank > Layout.WaterLevel + 0.05f && bank > deckY - 0.25f,
                $"pier reaches the bank (ground {bank:F2} under the shore end, deck {deckY:F2})");
        }

        // Alleyana: human height and standing on the ground.
        if (level.GetNodeOrNull<Node3D>("Alleyana") is { } friend)
        {
            // Measure where her eyes really are, not a bounding box (helper bones can inflate it).
            float eyeY = float.NaN;
            foreach (var sk in ModelUtil.FindAll<Skeleton3D>(friend))
                for (int i = 0; i < sk.GetBoneCount(); i++)
                {
                    string n = sk.GetBoneName(i).ToString().ToLowerInvariant();
                    if (n.Contains("eye") && !n.Contains("brow") && !n.Contains("lid") && !n.Contains("lash"))
                        eyeY = (sk.GlobalTransform * sk.GetBoneGlobalPose(i)).Origin.Y - friend.GlobalPosition.Y;
                }
            if (float.IsNaN(eyeY)) eyeY = ModelUtil.LocalBounds(friend).Size.Y * 0.935f;
            Check(eyeY > 1.5f && eyeY < 1.65f, $"Alleyana's eyes are at adult height ({eyeY:F2} m; player's are {PlayerController.StandEye:F2} m)");
        }

        await Seconds(1.5f);
        float ground = Terrain.SampleHeight(player.GlobalPosition.X, player.GlobalPosition.Z);
        Check(player.IsOnFloor() && Mathf.Abs(player.GlobalPosition.Y - ground) < 0.15f,
            $"player stands on the ground (y {player.GlobalPosition.Y:F2}, ground {ground:F2})");

        float walk = await MeasureSpeed(player, "move_forward");
        float sprint = await MeasureSpeed(player, "move_forward", "sprint");
        float crouch = await MeasureSpeed(player, "move_forward", "crouch");
        Check(walk > 3f && walk < 3.6f, $"walk speed {walk:F2} m/s");
        Check(sprint > walk * 1.6f, $"sprint speed {sprint:F2} m/s");
        Check(crouch < walk * 0.6f, $"crouch speed {crouch:F2} m/s");
        Check(player.Stamina < 1f, $"sprinting used stamina ({player.Stamina:F2} left)");
        CheckTreesOnGround(level);

        foreach (var creature in level.Creatures)
            Check(creature.MaxChaseSpeed < PlayerController.SprintSpeed,
                $"{creature.Spec.Name} maximum chase speed {creature.MaxChaseSpeed:F2} is below sprint {PlayerController.SprintSpeed:F2}");

        await TestKeysGateAndExit(level, player, gm);
        await TestDoor(player);
        await TestLadder(level, player);
        await TestMechanics(level, player, gm);
        await TestCreatureMovementAndCatch(level, player, gm);
        await TestDeathCameraAndRestart(level, player, gm);
        Finish();
    }

    private async System.Threading.Tasks.Task TestMechanics(LevelBuilder level, PlayerController player, GameManager gm)
    {
        foreach (var c in level.Creatures) c.SetPhysicsProcess(false);
        var heard = new List<string>();
        gm.Message += (who, text) => { if (who != null) heard.Add($"{who}: {text}"); };
        player.SetPhysicsProcess(true);

        // Swimming: float with the eyes above water, then swim into the bank and climb out.
        Teleport(player, new Vector3(Layout.LakeCenter.X, Layout.WaterLevel - 1.2f, Layout.LakeCenter.Y - 6));
        player.Rotation = Vector3.Zero; // north, away from the pier
        await Seconds(1f);
        Check(player.IsSwimming && player.Head.GlobalPosition.Y > Layout.WaterLevel,
            $"in deep water the player swims with the eyes above water (eyes {player.Head.GlobalPosition.Y:F2}, water {Layout.WaterLevel:F2})");
        Input.ActionPress("move_forward");
        float swimT = 0;
        while (swimT < 14 && (player.IsSwimming || player.GlobalPosition.Y < Layout.WaterLevel)) { await Seconds(0.25f); swimT += 0.25f; }
        Input.ActionRelease("move_forward");
        Check(!player.IsSwimming && player.GlobalPosition.Y > Layout.WaterLevel - 0.1f,
            $"swimming into the bank climbs out ({swimT:F1} s)");

        var open = Terrain.OnGround(Layout.PlayerStart.X, Layout.PlayerStart.Z);
        Vector3 Ahead(float m) => Terrain.OnGround(open.X, open.Z - m) + Vector3.Up * 0.02f;

        // Antler Hollow cannot move while the flashlight is on it.
        var antler = level.Creatures.FirstOrDefault(c => c.Spec.Name == "Antler Hollow");
        if (antler != null)
        {
            Teleport(player, open);
            player.Rotation = Vector3.Zero;
            player.Head.Rotation = Vector3.Zero;
            player.Flashlight.SetBattery(1);
            player.Flashlight.SetOn(true);
            antler.TestReset(Ahead(12), CreatureState.Patrol);
            antler.SetPhysicsProcess(true);
            await Seconds(0.4f);
            var lit = antler.GlobalPosition;
            await Seconds(1f);
            Check(antler.IsFrozen && antler.GlobalPosition.DistanceTo(lit) < 0.05f, "Antler Hollow can't move while the flashlight is on it");
            player.Flashlight.SetOn(false);
            await Seconds(1.2f);
            Check(antler.GlobalPosition.DistanceTo(lit) > 0.2f, $"Antler Hollow moves again in the dark ({antler.GlobalPosition.DistanceTo(lit):F2} m)");
            antler.SetPhysicsProcess(false);
            antler.TestReset(Terrain.OnGround(-26, 40), CreatureState.Patrol);
        }

        // The Watcher: crouching past is safe; walking close makes her lunge. Alleyana shouts.
        var watcher = level.Creatures.FirstOrDefault(c => c.Spec.Name == "The Watcher");
        if (watcher != null)
        {
            Teleport(player, open);
            player.Rotation = Vector3.Zero;
            watcher.TestReset(Terrain.OnGround(open.X + 5, open.Z - 3), CreatureState.Rooted);
            watcher.SetPhysicsProcess(true);
            Input.ActionPress("crouch");
            Input.ActionPress("move_forward");
            await Seconds(1.5f);
            Input.ActionRelease("move_forward");
            Input.ActionRelease("crouch");
            Check(watcher.State == CreatureState.Rooted, $"crouching past the Watcher doesn't wake her (state {watcher.State})");
            Input.ActionPress("move_back");
            await Seconds(0.8f);
            Input.ActionRelease("move_back");
            Check(watcher.State == CreatureState.Chase, $"walking near the Watcher makes her lunge (state {watcher.State})");
            await Seconds(0.2f);
            // She waits 15 s between warnings, so either chase above may have triggered it.
            Check(heard.Any(h => h.StartsWith(Companion.FriendName) && (h.Contains("Run") || h.Contains("RUN") || h.Contains("after you"))),
                $"Alleyana shouts a warning when a chase starts ({string.Join(" | ", heard)})");
            watcher.SetPhysicsProcess(false);
            watcher.TestReset(Terrain.OnGround(25, -23), CreatureState.Rooted);
        }

        // A spare battery refills the flashlight.
        var battery = GetTree().GetNodesInGroup("batteries").OfType<Pickup>()
            .OrderBy(b => b.GlobalPosition.DistanceTo(Layout.Campfire)).FirstOrDefault();
        if (battery != null)
        {
            player.Flashlight.SetBattery(0.2f);
            Teleport(player, battery.GlobalPosition);
            await Seconds(0.4f);
            bool taken = !IsInstanceValid(battery) || battery.IsQueuedForDeletion();
            Check(player.Flashlight.Battery > 0.99f && taken,
                $"a spare battery refills the flashlight ({player.Flashlight.Battery:F2})");
        }

        // Pause and resume.
        gm.TogglePause();
        Check(gm.State == GameState.Paused && GetTree().Paused, "Esc pauses the game");
        gm.TogglePause();
        Check(gm.State == GameState.Playing && !GetTree().Paused, "Esc again resumes");
    }

    private async System.Threading.Tasks.Task TestDeathCameraAndRestart(LevelBuilder level, PlayerController player, GameManager gm)
    {
        if (gm.State == GameState.Lost && gm.Killer != null)
        {
            await Seconds(1.0f);
            var cam = player.Camera;
            var want = (gm.Killer.GlobalPosition + Vector3.Up * 1.5f - cam.GlobalPosition).Normalized();
            float angle = Mathf.RadToDeg((-cam.GlobalTransform.Basis.Z).AngleTo(want));
            Check(angle < 30, $"the death camera turns to face the creature ({angle:F0}° off)");
        }

        gm.Restart();
        await Frames(10);
        await Seconds(1f);
        var fresh = GetTree().CurrentScene as LevelBuilder;
        var gm2 = GameManager.Instance;
        Check(fresh != null && fresh != level && gm2 != null && gm2.State == GameState.Playing && gm2.Keys == 0 && fresh.Player != null,
            $"restart starts a fresh game (state {gm2?.State}, keys {gm2?.Keys})");
    }

    private async System.Threading.Tasks.Task TestDoor(PlayerController player)
    {
        var door = GetTree().GetNodesInGroup("doors").OfType<Door>().FirstOrDefault();
        Check(door != null, "door test has a door");
        if (door == null) return;

        player.SetPhysicsProcess(false);
        Teleport(player, door.DoorCenter + Vector3.Down);
        await Frames(2);
        Check(player.NearestDoor() == door, "nearby door is selected for interaction");
        player._UnhandledInput(new InputEventAction { Action = "interact", Pressed = true });
        Check(door.IsOpen, "door opens with E");
        await Seconds(0.8f);
        Check(Mathf.Abs(door.RotationDegrees.Y) > 90, "door hinge rotates open");
        player.SetPhysicsProcess(true);
    }

    private async System.Threading.Tasks.Task TestLadder(LevelBuilder level, PlayerController player)
    {
        var ladder = level.TowerLadder;
        Check(ladder != null, "watchtower ladder exists");
        if (ladder == null) return;

        player.SetPhysicsProcess(true);
        Teleport(player, ladder.Bottom);
        var toLadder = ladder.Hatch - ladder.Bottom;
        // Facing away: W walks off instead of climbing.
        player.Rotation = new Vector3(0, Mathf.Atan2(toLadder.X, toLadder.Z), 0);
        await Seconds(0.2f);
        Input.ActionPress("move_forward");
        await Seconds(0.4f);
        Check(!player.IsClimbing, "walking away from the ladder with W does not climb");
        Input.ActionRelease("move_forward");
        Teleport(player, ladder.Bottom);
        player.Rotation = new Vector3(0, Mathf.Atan2(-toLadder.X, -toLadder.Z), 0);
        await Seconds(0.2f);
        Input.ActionPress("move_forward");
        await Seconds(0.4f);
        Check(player.IsClimbing, "holding W while facing the ladder starts climbing up");
        float raisedY = player.GlobalPosition.Y;
        Input.ActionRelease("move_forward");
        await Seconds(0.25f);
        Check(Mathf.Abs(player.GlobalPosition.Y - raisedY) < 0.03f,
            "releasing climb input stops vertical movement");

        Input.ActionPress("move_back");
        await Seconds(0.3f);
        Check(player.GlobalPosition.Y < raisedY - 0.2f, "S immediately reverses the climb");
        Input.ActionRelease("move_back");

        Input.ActionPress("move_forward");
        await WaitForClimb(player);
        Input.ActionRelease("move_forward");
        // The imported tower collision shifts the capsule slightly at the step-off edge.
        Check(player.GlobalPosition.DistanceTo(ladder.TopExit) < 0.65f,
            $"holding W climbs and steps onto the tower floor (at {player.GlobalPosition}, expected {ladder.TopExit})");

        // Walk around on the cabin floor: there must be headroom under the roof.
        var floorStart = player.GlobalPosition;
        player.Rotation = Vector3.Zero; // face north, across the open floor towards the key's corner
        Input.ActionPress("move_forward");
        await Seconds(0.6f);
        Input.ActionRelease("move_forward");
        float walked = new Vector2(player.GlobalPosition.X - floorStart.X, player.GlobalPosition.Z - floorStart.Z).Length();
        Check(walked > 0.6f && Mathf.Abs(player.GlobalPosition.Y - floorStart.Y) < 0.2f,
            $"the player can walk on the tower floor ({walked:F2} m)");

        Teleport(player, ladder.TopExit);
        await Seconds(0.2f);
        Input.ActionPress("move_back");
        await Seconds(0.2f);
        Check(player.IsClimbing, "holding S at the top starts climbing down");
        await WaitForClimb(player);
        Input.ActionRelease("move_back");
        Check(player.GlobalPosition.DistanceTo(ladder.Bottom) < 0.15f, "holding S returns to the ladder bottom");
    }

    private async System.Threading.Tasks.Task WaitForClimb(PlayerController player)
    {
        for (int i = 0; i < 120 && player.IsClimbing; i++) await Seconds(0.1f);
        Check(!player.IsClimbing, "direct climb completes within twelve seconds");
    }

    private async System.Threading.Tasks.Task TestKeysGateAndExit(LevelBuilder level, PlayerController player, GameManager gm)
    {
        var keys = GetTree().GetNodesInGroup("keys").OfType<Pickup>().OrderBy(k => k.Landmark).ToArray();
        for (int i = 0; i < keys.Length; i++)
        {
            Teleport(player, keys[i].GlobalPosition + Vector3.Up * 0.05f);
            await Seconds(0.2f);
            Check(gm.Keys == i + 1, $"collecting {keys[i].Landmark} key increments score to {i + 1}");
        }
        Check(gm.Keys == GameManager.KeysNeeded, "collecting all four keys reaches the required score");
        Check(level.Creatures.All(c => c.IsAwake && c.Visible), "each key wakes its configured creature");
        await Seconds(3f);
        Check(level.Gate.IsOpen && level.Gate.OpenAmount > 0.95f, "collecting all keys opens the gate");

        Teleport(player, level.Gate.ToGlobal(new Vector3(0, 0.1f, -4)));
        await Seconds(0.3f);
        Check(gm.State == GameState.Won, "walking into the open exit area wins");
        if (gm.State != GameState.Playing) gm.StartGame();
    }

    private async System.Threading.Tasks.Task TestCreatureMovementAndCatch(LevelBuilder level, PlayerController player, GameManager gm)
    {
        var zombie = level.Creatures.FirstOrDefault(c => c.Spec.Name == "The Dead Camper");
        Check(zombie != null, "creature movement test has the Dead Camper");
        if (zombie == null) return;

        Teleport(player, Terrain.OnGround(Layout.PlayerStart.X, Layout.PlayerStart.Z));
        zombie.GlobalPosition = Terrain.OnGround(-5, -38) + Vector3.Up * 0.02f;
        zombie.SetPhysicsProcess(true);
        await Seconds(0.5f);
        var start = zombie.GlobalPosition;
        await Seconds(1.5f);
        float moved = zombie.GlobalPosition.DistanceTo(start);
        Check(moved > 0.15f, $"creature moves on the navmesh ({moved:F2} m)" + (moved > 0.15f ? "" : " " + zombie.DebugInfo));
        float zg = GroundUnder(zombie);
        Check(Mathf.Abs(zombie.GlobalPosition.Y - zg) < 0.08f, $"walking creature stands on the ground (feet {zombie.GlobalPosition.Y:F2}, ground {zg:F2})");

        if (level.GetNodeOrNull<Node3D>("Alleyana") is { } friend)
        {
            friend.SetPhysicsProcess(true);
            Teleport(player, Terrain.OnGround(Layout.PlayerStart.X + 10, Layout.PlayerStart.Z - 12));
            var fStart = friend.GlobalPosition;
            await Seconds(2.5f);
            float fg = GroundUnder(friend);
            Check(friend.GlobalPosition.DistanceTo(fStart) > 1f && Mathf.Abs(friend.GlobalPosition.Y - fg) < 0.08f,
                $"Alleyana follows with her feet on the ground (feet {friend.GlobalPosition.Y:F2}, ground {fg:F2})");
        }

        zombie.GlobalPosition = player.GlobalPosition + Vector3.Right;
        await Seconds(0.2f);
        Check(gm.State == GameState.Lost && gm.CaughtBy == "The Dead Camper",
            "a creature one metre away causes a named game over");
    }

    private static void Teleport(PlayerController player, Vector3 at)
    {
        player.Velocity = Vector3.Zero;
        player.GlobalPosition = at;
    }

    private async System.Threading.Tasks.Task<float> MeasureSpeed(PlayerController p, params string[] actions)
    {
        foreach (var a in actions) Input.ActionPress(a);
        await Seconds(0.6f);
        var start = p.GlobalPosition;
        await Seconds(1f);
        var moved = p.GlobalPosition - start;
        foreach (var a in actions) Input.ActionRelease(a);
        await Seconds(0.5f);
        return new Vector2(moved.X, moved.Z).Length();
    }

    /// <summary>Every tree's base must be at or just below the physics ground under it.</summary>
    private void CheckTreesOnGround(LevelBuilder level)
    {
        var space = level.GetWorld3D().DirectSpaceState;
        var trees = level.GetNode<Node3D>("Trees");
        var obstacles = level.GetNode<StaticBody3D>("Obstacles").GetRid();
        int floating = 0, total = 0;
        foreach (var child in trees.GetChildren())
        {
            var t = (Node3D)child;
            var p = t.GlobalPosition;
            var query = PhysicsRayQueryParameters3D.Create(p + Vector3.Up * 50, p + Vector3.Down * 50);
            query.Exclude = new Godot.Collections.Array<Rid> { obstacles };
            var hit = space.IntersectRay(query);
            total++;
            if (hit.Count == 0) continue;
            float groundY = ((Vector3)hit["position"]).Y;
            if (p.Y > groundY + 0.02f) { floating++; if (floating <= 3) GD.Print($"  floating tree at {p} (ground {groundY:F2})"); }
        }
        Check(total > 500 && floating == 0, $"all {total} trees touch the ground ({floating} floating)");
    }

    private float GroundUnder(Node3D who)
    {
        var p = who.GlobalPosition;
        var q = PhysicsRayQueryParameters3D.Create(p + Vector3.Up * 1f, p + Vector3.Down * 3f);
        if (GetTree().GetFirstNodeInGroup("player") is CollisionObject3D pl) q.Exclude = new Godot.Collections.Array<Rid> { pl.GetRid() };
        var hit = who.GetWorld3D().DirectSpaceState.IntersectRay(q);
        return hit.Count > 0 ? ((Vector3)hit["position"]).Y : Terrain.SampleHeight(p.X, p.Z);
    }

    private void Check(bool ok, string what)
    {
        GD.Print((ok ? "PASS " : "FAIL ") + what);
        if (!ok) _failures.Add(what);
    }

    private void Finish()
    {
        GD.Print(_failures.Count == 0 ? "ALL PASSED" : $"{_failures.Count} FAILED");
        GetTree().Quit(_failures.Count == 0 ? 0 : 1);
    }

    private async System.Threading.Tasks.Task Frames(int n)
    {
        for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private async System.Threading.Tasks.Task Seconds(float s) =>
        await ToSignal(GetTree().CreateTimer(s, true, true), SceneTreeTimer.SignalName.Timeout);
}
