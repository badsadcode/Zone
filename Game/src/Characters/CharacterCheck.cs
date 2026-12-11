using System.Linq;
using Godot;

namespace Zone.Game.Characters;

/// <summary>
/// <c>-- --chartest=&lt;file.glb&gt;</c>: load a character the way Godot imports glTF, list its animations, play Walk and
/// check the skeleton really moves. Prints ZONE_CHAR and quits (exit 1 on failure). For checking BadCharacters exports.
/// </summary>
public static class CharacterCheck
{
    public static void Run(Node host, string path)
    {
        var doc = new GltfDocument();
        var state = new GltfState();
        var err = doc.AppendFromFile(path, state);
        if (err != Error.Ok) { Done(host, $"file={path} result=FAIL load {err}"); return; }
        var scene = doc.GenerateScene(state) as Node3D;
        if (scene is null) { Done(host, $"file={path} result=FAIL no scene"); return; }
        host.AddChild(scene);

        var player = Find<AnimationPlayer>(scene);
        var skeleton = Find<Skeleton3D>(scene);
        if (player is null || skeleton is null) { Done(host, $"file={path} result=FAIL animation player {player is not null}, skeleton {skeleton is not null}"); return; }

        var names = player.GetAnimationList();
        // Play Walk and compare every bone's pose a quarter of the way through with the start.
        player.Play(names.Contains("Walk") ? "Walk" : names[0]);
        player.Seek(0, true);
        var a = Enumerable.Range(0, skeleton.GetBoneCount()).Select(skeleton.GetBonePose).ToArray();
        player.Seek(player.CurrentAnimationLength * 0.25, true);
        var b = Enumerable.Range(0, skeleton.GetBoneCount()).Select(skeleton.GetBonePose).ToArray();
        int moved = Enumerable.Range(0, a.Length).Count(i => !a[i].IsEqualApprox(b[i]));
        bool ok = names.Length > 0 && moved > 0;
        Done(host, $"file={System.IO.Path.GetFileName(path)} animations={names.Length} bones={skeleton.GetBoneCount()} " +
                   $"walk_moves_bones={moved} result={(ok ? "ok" : "FAIL")}", ok);
    }

    private static void Done(Node host, string line, bool ok = false)
    {
        GD.Print("ZONE_CHAR " + line);
        host.GetTree().Quit(ok ? 0 : 1);
    }

    private static T? Find<T>(Node n) where T : Node =>
        n as T ?? n.GetChildren().Select(Find<T>).FirstOrDefault(x => x is not null);
}
