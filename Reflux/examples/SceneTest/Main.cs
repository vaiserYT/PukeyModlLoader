using System;
using Reflux.Api;

// A temporary actor without a mesh, sound or collision. Only our own objects are modified.
public sealed class SceneTest : IMod
{
    bool tested;
    public void OnLoad(IModContext ctx)
    {
        ctx.OnTitleOpenedAsync(async () =>
        {
            if (tested) return;
            tested = true;
            var actors = ctx.Game.Actors;
            var player = await actors.FindFirstAsync("/Script/Engine.PlayerController");
            if (player == null) throw new Exception("No player controller.");
            ctx.Log("Controller: " + player.FullName);
            var actor = await actors.SpawnAsync("/Script/Engine.Actor", default);
            ctx.Log("Spawned " + actor.FullName);
            try
            {
                const string scene = "/Script/Engine.SceneComponent";
                var root = await actor.AddComponentAsync(scene);
                ctx.Log("Added " + root.FullName);
                var found = await actor.ComponentsAsync(scene);
                if (found.Length != 1 || found[0].FullName != root.FullName)
                    throw new Exception("Unexpected components.");
                var transform = new WorldTransform(new(10,20,30), new(15,45,-5), new(2,2,2));
                await actor.SetTransformAsync(transform);
                var value = await root.GetTransformAsync();
                ctx.Log("Component transform: " + value);
                if (Math.Abs(value.Location.Z - 30) > 0.01 || Math.Abs(value.Rotation.Yaw - 45) > 0.01 ||
                    Math.Abs(value.Rotation.Pitch - 15) > 0.01 || Math.Abs(value.Rotation.Roll + 5) > 0.01 ||
                    Math.Abs(value.Scale.X - 2) > 0.01) throw new Exception("Transform did not propagate.");
                await actor.SetHiddenAsync(true);
                await root.SetVisibleAsync(false);
                await root.SetActiveAsync(true);
                if (!await actor.IsHiddenAsync() || await root.IsVisibleAsync() || !await root.IsActiveAsync())
                    throw new Exception("Visibility or activation did not change.");
                await root.DestroyAsync();
                if (await actor.ComponentAsync(scene) != null) throw new Exception("Component still attached.");
                ctx.Log("Component removed.");
            }
            finally { await actor.DestroyAsync(); }
            ctx.Log("Scene test passed. Temporary actor removed.");
        });
    }
}
