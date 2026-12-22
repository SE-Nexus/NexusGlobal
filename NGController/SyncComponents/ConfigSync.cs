using NGController.Services;
using NexusAPI.Networking;
using NexusAPI.Structures;
using System.Threading.Tasks;
using NLog;
using NexusAPI.Messages;
using System.Linq;
using NGController.Configs;

namespace NGController.SyncComponents
{
    public class ConfigSync : ControllerServiceAPI
    {
        private static Logger log = LogManager.GetCurrentClassLogger();
        private readonly ScriptService _scriptService;

        private readonly ControllerConfigService _configs;
        private readonly SyncGroupService _syncGroups;


        public ConfigSync(ScriptService scriptService, ControllerConfigService configs, SyncGroupService syncGroups)
        {
            _syncGroups = syncGroups;
            _configs = configs;
            _scriptService = scriptService;
        }

        public override void StartNetworking()
        {
            log.Info("Starting config sync!");
            NetRequestReply.TrySubscribe(DirectMsgType.ConfigsRequest, getAllConfigs);
            base.StartNetworking();
        }

        public async Task<bool> getAllConfigs(Msg msg)
        {
            log.Info("Configs requested");

            if (!msg.GetMessage(out ConfigRequest request))
                return false;


            //The server runs in this group until it restarts
            _syncGroups.SetActiveGroup(msg.fromServer);

            BaseConfig mainConfig = _configs.MainConfigs;

            request._clusterAPIs = mainConfig.ConfiguredClusters.Select(x => x.Serializable).ToArray();
            request._serverAPIs = mainConfig.ConfiguredServers.Select(x => x.Serializable).ToArray();
            request._sectorAPIs = mainConfig.ConfiguredSectors.Select(x => x.Serializable).ToArray();
            request._configGroupAPIs = mainConfig.ConfiguredSettings.Select(x => x.Serializable).ToArray();
            request._gateAPIs = mainConfig.ConfiguredGates.Select(x => x.Serializable).ToArray();
            request._warpAPIs = mainConfig.ConfiguredWarps.ToArray();
            request._allScripts = _scriptService.getAllScripts();

            msg.UpdateMessageData(request);
            return true;
        }
    }
}
