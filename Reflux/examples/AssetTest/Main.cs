using Reflux.Api;

public sealed class AssetTest : IMod
{
    public void OnLoad(IModContext ctx)
    {
        const string Dice = "/Game/Bacchus/Art/Enviroment/Fab_Asset/Dices/Meshes/";
        const string Sound = "/Game/Bacchus/Audio/SE/";
        const string Icon = "/Game/Bacchus/Art/UI/Common/Texture/";
        ctx.OnTitleOpened(() =>
        {
            void Test(AssetKind kind, string a, string b) => ctx.Run(async () =>
                ctx.Log($"Verified {kind} swap {await ctx.Game.TestAssetSwapAsync(kind, a, b)}"));
            Test(AssetKind.Texture, Icon + "HELP_ICON", Icon + "fam_serif_Wait_icon");
            Test(AssetKind.Sound, Sound + "ArtNext", Sound + "Baccuhs_NumberDown_1");
            Test(AssetKind.StaticMesh, Dice + "SM_Dice_1", Dice + "SM_Dices_DND_D20");
        });
    }
}
