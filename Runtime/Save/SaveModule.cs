using BaseUnity.Core;
namespace BaseUnity.Save
{
    public class SaveModule : ModuleInstaller
    {
        public override int Priority => -100;
        protected virtual string SaveDirectory => BuildEnvironment.SaveDirectory;
        public override void Install(ModuleBootstrap bootstrap) { bootstrap.Services.Register<ISaveStore>(new JsonSaveStore(SaveDirectory)); }
    }
}
