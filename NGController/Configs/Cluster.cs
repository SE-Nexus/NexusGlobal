using NGController.Services;
using NexusAPI.Structures;
using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Xml.Serialization;
using NexusAPI.ConfigAPI;

namespace NGController.Configs
{
    [System.Reflection.Obfuscation()]
    public class Cluster : SharedViewModel, IDataErrorInfo
    {
        private ClusterData _data = new ClusterData();

        public Cluster()
        {

        }

        public ClusterData Serializable => _data;

        public byte ClusterID 
        { 
            get => _data.ClusterID; 
            set => SetValue(x => _data.ClusterID = x, value); 
        }

        public string ClusterName 
        { 
            get => _data.ClusterName; 
            set => SetValue(x => _data.ClusterName = x, value); 
        }

        public string ClusterDescription 
        { 
            get => _data.ClusterDescription; 
            set => SetValue(x => _data.ClusterDescription = x, value); 
        }

        public byte LobbyServerID 
        { 
            get => _data.LobbyServerID; 
            set => SetValue(x => _data.LobbyServerID = x, value); 
        }

        public ushort GeneralSector 
        { 
            get => _data.GeneralSectorID; 
            set => SetValue(x => _data.GeneralSectorID = x, value); 
        }

        public byte SyncGroup
        {
            get => _data.SyncGroup;
            set => SetValue(x => _data.SyncGroup = x, value);
        }

        //Does not update live? Prob need observable prop
        [XmlIgnore]
        public int ServerCount => servers.Where(x => x.OnClusterID == ClusterID).Count();


        /* DO NOT DELETE... USED BY UI */
        [XmlIgnore]
        public ObservableCollection<Server> servers { get { return ControllerConfigService.Current.ConfiguredServers; } }

        [XmlIgnore]
        public ObservableCollection<Sector> sectors { get { return ControllerConfigService.Current.ConfiguredSectors; } }


        public string Error => throw new NotImplementedException();

        public string this[string columnName]
        {
            get
            {
                string result = null;

                if (columnName == "ClusterID")
                {
                    if (ClusterID <= 0 || ClusterID > 255 || ControllerConfigService.Current.ConfiguredClusters.Any(x => x != this && x.ClusterID == ClusterID))
                        result = "Please enter a valid unique ClusterID! Min: 1, Max:255";
                }else if (columnName == "LobbyServerID")
                {
                    if (LobbyServerID <= 1)
                        result = "Please enter a valid Lobby Server!";
                }

                return result;
            }
        }
    }


}
