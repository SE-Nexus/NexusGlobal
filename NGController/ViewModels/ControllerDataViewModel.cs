using CommunityToolkit.Mvvm.ComponentModel;
using NGController.Configs;
using NGController.Services;
using NGController.SyncComponents;
using System.Collections.Generic;
using System.Linq;
using Microsoft.EntityFrameworkCore;
using NGController.SQL.Tables;
using Wpf.Ui.Controls;
using NGController.SQL;
using System;
using System.Threading;
using System.Windows;

namespace NGController.ViewModels
{
    public partial class ControllerDataViewModel : ObservableObject, INavigationAware
    {
        public BaseConfig Config { get; }
        private IEnumerable<IdentityTable> _filteredCollection = Array.Empty<IdentityTable>();

        private readonly Timer searchTimer;
        private readonly TimeSpan SearchChangeTimeout = TimeSpan.FromSeconds(1);
        private CancellationTokenSource searchCancelToken = new CancellationTokenSource();

        public IEnumerable<IdentityTable> FilteredCollection
        {
            get
            {
                return _filteredCollection;
            }
            set
            {
                SetProperty(ref _filteredCollection, value, "FilteredCollection");
            }
        }


        private string _searchText = string.Empty;
        public string SearchText 
        { 
            get 
            { 
                return _searchText; 
            } 
            set 
            { 
                SetProperty(ref _searchText, value, "SearchText");
                OnSearchTextChanged();
            } 
        }

        [ObservableProperty]
        private int _filteredCount;

        [ObservableProperty]
        private int _totalCount;
        [ObservableProperty]
        private uint _sandboxSize;

        /// <summary>Sync groups that can be viewed and imported.</summary>
        [ObservableProperty]
        private List<byte> _syncGroups;

        /// <summary>The sync group whose size is shown and that a dropped save is imported to.</summary>
        [ObservableProperty]
        private byte _selectedSyncGroup;

        private readonly SaveSync _saveSync;
        private readonly SyncGroupService _syncGroupService;

        private ControllerSQLService _controllerSQLService;

        private ControllerConfigService _controllerConfigService;

        public ControllerDataViewModel(ControllerSQLService SQL, ControllerConfigService configs, SaveSync saveSync, SyncGroupService syncGroupService)
        {
            Config = configs.MainConfigs;

            _controllerSQLService = SQL;
            _controllerConfigService = configs;

            searchTimer = new Timer(UpdateSearchResults);

            _saveSync = saveSync;
            _syncGroupService = syncGroupService;

            SyncGroups = syncGroupService.GetConfiguredGroups();
            SandboxSize = saveSync.GetSandboxSize(SelectedSyncGroup);
            saveSync.SandboxSizeChanged += (syncGroup, size) =>
            {
                if (syncGroup == SelectedSyncGroup)
                    SandboxSize = size;
            };
        }

        partial void OnSelectedSyncGroupChanged(byte value)
        {
            SandboxSize = _saveSync.GetSandboxSize(value);
        }

        private void RefreshSyncGroups()
        {
            List<byte> groups = _syncGroupService.GetConfiguredGroups();
            if (groups.SequenceEqual(SyncGroups))
                return;

            byte selected = SelectedSyncGroup;
            SyncGroups = groups;
            SelectedSyncGroup = groups.Contains(selected) ? selected : (byte)0;
        }

        public void OnNavigatedFrom()
        {

        }

        public void OnNavigatedTo()
        {
            RefreshSyncGroups();

            if (!_controllerSQLService.IsConnected)
                return;

            OnSearchTextChanged();
        }

        private void OnSearchTextChanged()
        {
            CancellationTokenSource oldCts = searchCancelToken;
            searchCancelToken = new CancellationTokenSource();
            oldCts.Cancel();

            searchTimer.Change(SearchChangeTimeout, Timeout.InfiniteTimeSpan);
        }

        private async void UpdateSearchResults(object state)
    {
            string searchText = SearchText;
            CancellationToken cancelToken = searchCancelToken.Token;

            if (!_controllerSQLService.TryOpenConnection(out SqlConnection sql))
                return;

            try
            {
                int totalCount;
                IdentityTable[] identities;
                using (sql)
                {
                    totalCount = await sql.IdentityTables.CountAsync(cancelToken);

                    if (searchText != null)
                        searchText = searchText.Trim();

                    if (string.IsNullOrEmpty(searchText))
                        identities = await sql.IdentityTables.Take(100).ToArrayAsync(cancelToken);
                    else
                        identities = await sql.IdentityTables.Where(x => x.DisplayName.Contains(searchText) || x.SteamID.ToString().Contains(searchText) || x.DiscordID.ToString().Contains(searchText)).Take(100).ToArrayAsync(cancelToken);
                }

                if (cancelToken.IsCancellationRequested)
                    return;

                await Application.Current.Dispatcher.BeginInvoke(() =>
                {
                    TotalCount = totalCount;
                    FilteredCount = identities.Length;
                    FilteredCollection = identities;
                });
            }
            catch (OperationCanceledException)
            {

            }


        }
    }
}
