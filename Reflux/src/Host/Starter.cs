namespace Reflux;

static class Starter
{
    public static string Create(string mods, string id, string template = "")
    {
        if (!Mods.IsId(id) || Mods.Disabled(id))
            throw new ArgumentException("Choose a lowercase mod ID such as example.hello without the .disabled suffix.");
        string target = Path.Combine(mods, id + Mods.Suffix);
        if (Directory.Exists(target) || Directory.Exists(Path.Combine(mods, id)) ||
            Directory.GetDirectories(mods).Select(d => Path.Combine(d, "mod.json"))
                .Where(File.Exists).Any(file => Json.Read<Manifest>(file).Id == id))
            throw new IOException($"Mod already exists: {id}");

        string temp = Directory.CreateDirectory(Path.Combine(mods, ".creating-" + Guid.NewGuid().ToString("N") + Mods.Suffix)).FullName;
        try
        {
            bool content = template == "--content";
            if (content) Directory.CreateDirectory(Path.Combine(temp, "Paks"));
            else
            {
                File.WriteAllText(Path.Combine(temp, "Main.cs"), template switch
                {
                    "--ui" => UiSource,
                    "--class" => ManagedSource,
                    _ => Source
                });
                File.WriteAllText(Path.Combine(temp, "Mod.csproj"), Project);
            }
            Json.Write(Path.Combine(temp, "mod.json"), new Manifest
                { Id = id, Name = id, Version = "1.0.0", Api = 1, Entry = content ? null : "Main.cs" });
            Directory.Move(temp, target);
        }
        finally
        {
            if (Directory.Exists(temp))
            {
                foreach (string name in new[] { "Main.cs", "Mod.csproj", "mod.json" })
                    File.Delete(Path.Combine(temp, name));
                if (Directory.Exists(Path.Combine(temp, "Paks"))) Directory.Delete(Path.Combine(temp, "Paks"));
                Directory.Delete(temp);
            }
        }
        return target;
    }

    const string UiSource = """
        using Reflux.Api;

        public sealed class PanelDemo : IMod
        {
            const string Art = "/Game/Bacchus/Art/UI/Common/Texture/";
            public void OnLoad(IModContext ctx)
            {
                var panel = ctx.UI.Window("Mod studio", UiAnchor.TopRight, 152, 270, 368);
                var image = panel.Image(Art + "HELP_ICON", 88);
                var status = panel.Text("Preview 1 of 2");
                var meter = panel.Progress("Level", .65f);
                panel.Slider("Intensity", .65f, 0, 1, value =>
                {
                    meter.Value = value;
                    ctx.Log($"Intensity = {value:F2}");
                });
                bool notify = true, alternate = false;
                panel.Toggle("Notifications", notify, value => { notify = value; ctx.Log($"Notifications = {value}"); });
                panel.Button("Change texture", () =>
                {
                    alternate = !alternate;
                    image.Value = Art + (alternate ? "fam_serif_Wait_icon" : "HELP_ICON");
                    status.Value = alternate ? "Preview 2 of 2" : "Preview 1 of 2";
                    ctx.Log(status.Value);
                    if (notify) ctx.UI.Notify("Texture preview changed");
                });
            }
        }
        """;

    const string ManagedSource = """
        using Reflux.Api;

        [UClass]
        public sealed class MyGameManager : UObject
        {
            [UProperty(Label = "Coins")]
            public int Coins = 100;

            [UFunction]
            public void AddCoins(int amount) => Coins = checked(Coins + amount);

            [OnEvent(GameEvent.Start)]
            public void OnStart()
            {
                AddCoins(50);
                Context.Log($"Starting balance = {Coins}");
            }

            [UFunction(Button = "Add 10 coins")]
            public string Claim()
            {
                AddCoins(10);
                return $"Demo balance = {Coins} coins";
            }
        }
        """;

    const string Source = """
        using Reflux.Api;

        public sealed class MyMod : IMod
        {
            public void OnLoad(IModContext ctx)
            {
                ctx.Log("Hello from " + ctx.Id);
                ctx.OnTitleOpened(() =>
                    ctx.Game.Version.Read(version => ctx.Log("Game " + version)));
                ctx.OnModsOpened(() => ctx.Log("Mods opened"));
                ctx.Command("hello", "Print a greeting", () => ctx.Log("Hello!"));
            }
        }
        """;

    const string Project = """
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup>
            <TargetFramework>net10.0</TargetFramework>
            <Nullable>enable</Nullable>
            <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
          </PropertyGroup>
          <ItemGroup>
            <Compile Include="Main.cs" />
            <Reference Include="Pukey.Game" Condition="Exists('..\..\Reflux\SDK\Pukey.Game.dll')">
              <HintPath>..\..\Reflux\SDK\Pukey.Game.dll</HintPath>
              <Private>false</Private>
            </Reference>
            <Reference Include="Reflux.Api">
              <HintPath>..\..\Reflux\bin\Reflux.Api.dll</HintPath>
              <Private>false</Private>
            </Reference>
          </ItemGroup>
        </Project>
        """;
}
