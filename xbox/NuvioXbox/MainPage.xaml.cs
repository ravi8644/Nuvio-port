using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Networking;
using Windows.Networking.Connectivity;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.System;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media.Imaging;

namespace NuvioXbox
{
    public sealed partial class MainPage : Page
    {
        private static readonly HttpClient Client = new HttpClient();
        private readonly ObservableCollection<AddonEntry> _addons = new ObservableCollection<AddonEntry>();
        private readonly ObservableCollection<CatalogEntry> _catalog = new ObservableCollection<CatalogEntry>();
        private readonly ObservableCollection<StreamEntry> _streams = new ObservableCollection<StreamEntry>();
        private readonly List<SubtitleCue> _subtitleCues = new List<SubtitleCue>();
        private readonly HashSet<string> _favorites = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly DispatcherTimer _subtitleTimer = new DispatcherTimer();
        private string _currentType = "movie";
        private string _profile = "Local";
        private bool _showFavorites;
        private string _searchQuery = "";
        private CatalogEntry _selected;
        private string _selectedEpisodeId;
        private LocalPortal _portal;

        public MainPage()
        {
            InitializeComponent();
            AddonList.ItemsSource = _addons;
            CatalogList.ItemsSource = _catalog;
            StreamList.ItemsSource = _streams;
            _subtitleTimer.Interval = TimeSpan.FromMilliseconds(250);
            _subtitleTimer.Tick += SubtitleTimer_Tick;
            Player.MediaPlayer.MediaOpened += Player_MediaOpened;
            Player.MediaPlayer.MediaFailed += Player_MediaFailed;
            Window.Current.CoreWindow.KeyDown += CoreWindow_KeyDown;
            Loaded += MainPage_Loaded;
        }

        private void CoreWindow_KeyDown(CoreWindow sender, KeyEventArgs e)
        {
            HandleNavigationKey(e.VirtualKey, e);
        }

        private void Page_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            HandleNavigationKey(e.Key, e);
        }

        private void HandleNavigationKey(VirtualKey key, object eventArgs)
        {
            if (SearchBox != null && SearchBox.FocusState == FocusState.Keyboard &&
                (key == VirtualKey.Left || key == VirtualKey.Right || key == VirtualKey.Enter || key == VirtualKey.Space))
                return;
            var handled = false;
            if (key == VirtualKey.GamepadB || key == VirtualKey.Escape)
            {
                if (PlayerShell.Visibility == Visibility.Visible) ClosePlayer_Click(null, null);
                else if (AddonManagerPanel.Visibility == Visibility.Visible) CloseAddonManager_Click(null, null);
                else if (DetailsShell.Visibility == Visibility.Visible) CloseDetails_Click(null, null);
                handled = true;
            }
            else if (DetailsShell.Visibility == Visibility.Visible)
            {
                if (key == VirtualKey.GamepadDPadLeft || key == VirtualKey.Left) { MoveSelection(StreamList, -1); handled = true; }
                else if (key == VirtualKey.GamepadDPadRight || key == VirtualKey.Right) { MoveSelection(StreamList, 1); handled = true; }
                else if (key == VirtualKey.GamepadA || key == VirtualKey.Enter || key == VirtualKey.Space)
                {
                    var stream = StreamList.SelectedItem as StreamEntry;
                    if (stream != null) PlayStreamAsync(stream);
                    handled = true;
                }
            }
            else if (AddonManagerPanel.Visibility == Visibility.Visible)
            {
                if (key == VirtualKey.GamepadDPadUp || key == VirtualKey.Up) { MoveSelection(AddonList, -1); handled = true; }
                else if (key == VirtualKey.GamepadDPadDown || key == VirtualKey.Down) { MoveSelection(AddonList, 1); handled = true; }
            }
            else if (MainShell.Visibility == Visibility.Visible)
            {
                if (key == VirtualKey.GamepadDPadLeft || key == VirtualKey.Left) { MoveSelection(CatalogList, -1); handled = true; }
                else if (key == VirtualKey.GamepadDPadRight || key == VirtualKey.Right) { MoveSelection(CatalogList, 1); handled = true; }
                else if (key == VirtualKey.GamepadA || key == VirtualKey.Enter || key == VirtualKey.Space)
                {
                    var item = CatalogList.SelectedItem as CatalogEntry;
                    if (item != null) SelectCatalogAsync(item);
                    handled = true;
                }
            }
            var routed = eventArgs as KeyRoutedEventArgs;
            if (routed != null) routed.Handled = handled;
            var core = eventArgs as KeyEventArgs;
            if (core != null) core.Handled = handled;
        }

        private void MoveSelection(ListView list, int delta)
        {
            if (list == null || list.Items.Count == 0) return;
            var index = list.SelectedIndex < 0 ? 0 : list.SelectedIndex + delta;
            if (index < 0) index = 0;
            if (index >= list.Items.Count) index = list.Items.Count - 1;
            list.SelectedIndex = index;
            list.ScrollIntoView(list.SelectedItem);
            list.Focus(FocusState.Keyboard);
        }

        private async void MainPage_Loaded(object sender, RoutedEventArgs e)
        {
            try
            {
                await StartPortalAsync();
                var saved = ApplicationData.Current.LocalSettings.Values["addon-manifests"] as string;
                if (!string.IsNullOrWhiteSpace(saved))
                {
                    var urls = JsonArray.Parse(saved);
                    foreach (var value in urls)
                        await LoadAddonAsync(value.GetString(), false);
                }
                _profile = ApplicationData.Current.LocalSettings.Values["profile-name"] as string ?? "Local";
                ProfileBox.Text = _profile;
                LoadFavorites();
                if (_addons.Count == 0)
                    StatusText.Text = "Adicione um manifesto de Stremio Addon. Plugins Nuvio Only não são compatíveis com este port.";
                else
                {
                    StatusText.Text = "Add-ons carregados. Escolha Filmes ou Séries para consultar os catálogos.";
                    RefreshCatalogs();
                }
            }
            catch (Exception ex)
            {
                StatusText.Text = "Não foi possível restaurar os add-ons: " + ex.Message;
            }
        }

        private async Task StartPortalAsync()
        {
            try
            {
                _portal = new LocalPortal(8765, QueueAddonFromPortal);
                await _portal.StartAsync();
            }
            catch (Exception ex)
            {
                StatusText.Text = "Portal local indisponível: " + ShortError(ex.Message);
            }
        }

        private async void QueueAddonFromPortal(string url)
        {
            await Dispatcher.RunAsync(CoreDispatcherPriority.Normal, async () => await LoadAddonAsync(url, true));
        }

        private void OpenPortal_Click(object sender, RoutedEventArgs e)
        {
            var host = NetworkInformation.GetHostNames().FirstOrDefault(h => h.Type == HostNameType.Ipv4 && h.CanonicalName != "127.0.0.1");
            if (host == null)
            {
                StatusText.Text = "Não encontrei o IP do Xbox. Confirme que Xbox e celular estão na mesma rede.";
                return;
            }
            StatusText.Text = "No celular, abra http://" + host.CanonicalName + ":8765 e envie um manifesto HTTPS. O app receberá o add-on automaticamente.";
        }

        private void Page_PointerMoved(object sender, PointerRoutedEventArgs e)
        {
            if (PlayerShell.Visibility == Visibility.Visible)
            {
                Window.Current.CoreWindow.PointerCursor = null;
                return;
            }
            var control = e.OriginalSource as Control;
            if (control != null && control.IsTabStop)
                control.Focus(FocusState.Pointer);
        }

        private void Page_PointerPressed(object sender, PointerRoutedEventArgs e)
        {
            if (PlayerShell.Visibility == Visibility.Visible)
            {
                Window.Current.CoreWindow.PointerCursor = null;
                return;
            }
            var control = e.OriginalSource as Control;
            if (control != null && control.IsTabStop)
                control.Focus(FocusState.Pointer);
        }

        private void Player_MediaOpened(MediaPlayer sender, object e)
        {
            PlayerHint.Text = "Vídeo carregado. Use os controles abaixo ou os controles do player para pausar e avançar.";
            StatusText.Text = "Vídeo iniciado: imagem, áudio e controles disponíveis.";
        }

        private void Player_MediaFailed(MediaPlayer sender, MediaPlayerFailedEventArgs e)
        {
            PlayerHint.Text = "O player não conseguiu decodificar este vídeo. Tente outro stream HTTP/HTTPS.";
            StatusText.Text = "Falha de vídeo: " + (e.ErrorMessage ?? "codec, DRM, headers ou formato não suportado pelo Xbox.");
        }

        private void Play_Click(object sender, RoutedEventArgs e)
        {
            try { Player.MediaPlayer.Play(); } catch (Exception ex) { StatusText.Text = "Não foi possível reproduzir: " + ShortError(ex.Message); }
        }

        private void Pause_Click(object sender, RoutedEventArgs e)
        {
            try { Player.MediaPlayer.Pause(); } catch (Exception ex) { StatusText.Text = "Não foi possível pausar: " + ShortError(ex.Message); }
        }

        private void BackTen_Click(object sender, RoutedEventArgs e) { SeekBy(TimeSpan.FromSeconds(-10)); }

        private void ForwardTen_Click(object sender, RoutedEventArgs e) { SeekBy(TimeSpan.FromSeconds(10)); }

        private void SeekBy(TimeSpan amount)
        {
            try
            {
                var session = Player.MediaPlayer.PlaybackSession;
                var target = session.Position + amount;
                if (target < TimeSpan.Zero) target = TimeSpan.Zero;
                if (session.NaturalDuration > TimeSpan.Zero && target > session.NaturalDuration) target = session.NaturalDuration;
                session.Position = target;
            }
            catch (Exception ex) { StatusText.Text = "Este stream não permite avanço: " + ShortError(ex.Message); }
        }

        private void SubtitleSettings_Click(object sender, RoutedEventArgs e)
        {
            SubtitlePanel.Visibility = SubtitlePanel.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
            StatusText.Text = SubtitlePanel.Visibility == Visibility.Visible
                ? "Legenda manual ativada. A seleção pt-BR é tentada automaticamente quando o add-on fornece SRT/WebVTT."
                : "Legenda ocultada.";
        }

        private void SubtitleSmaller_Click(object sender, RoutedEventArgs e)
        {
            SubtitleOverlay.FontSize = Math.Max(16, SubtitleOverlay.FontSize - 2);
        }

        private void SubtitleLarger_Click(object sender, RoutedEventArgs e)
        {
            SubtitleOverlay.FontSize = Math.Min(42, SubtitleOverlay.FontSize + 2);
        }

        private void ClosePlayer_Click(object sender, RoutedEventArgs e)
        {
            try { Player.MediaPlayer.Pause(); } catch { }
            PlayerShell.Visibility = Visibility.Collapsed;
            Window.Current.CoreWindow.PointerCursor = new CoreCursor(CoreCursorType.Arrow, 0);
            DetailsShell.Visibility = _selected == null ? Visibility.Collapsed : Visibility.Visible;
            MainShell.Visibility = _selected == null ? Visibility.Visible : Visibility.Collapsed;
            StatusText.Text = "Você voltou aos detalhes. Escolha outro domínio ou qualidade.";
        }

        private async void AddAddon_Click(object sender, RoutedEventArgs e)
        {
            var url = ManifestUrlBox.Text == null ? "" : ManifestUrlBox.Text.Trim();
            if (string.IsNullOrWhiteSpace(url))
            {
                StatusText.Text = "Cole a URL completa do manifesto.";
                return;
            }
            url = NormalizeAddonUrl(url);
            await LoadAddonAsync(url, true);
        }

        private async void ImportAddonFile_Click(object sender, RoutedEventArgs e)
        {
            var picker = new FileOpenPicker
            {
                SuggestedStartLocation = PickerLocationId.Downloads,
                ViewMode = PickerViewMode.List
            };
            picker.FileTypeFilter.Add(".txt");
            picker.FileTypeFilter.Add(".json");
            var file = await picker.PickSingleFileAsync();
            if (file == null) return;

            try
            {
                var text = await FileIO.ReadTextAsync(file);
                var matches = Regex.Matches(text ?? "", "https?://[^\\s\"'<>]+", RegexOptions.IgnoreCase);
                var urls = matches.Cast<Match>()
                    .Select(m => m.Value.TrimEnd(',', ';', ')', ']', '}'))
                    .Where(u => u.IndexOf("manifest", StringComparison.OrdinalIgnoreCase) >= 0 || u.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                if (urls.Count == 0)
                {
                    StatusText.Text = "O arquivo não contém URLs de manifestos. Salve um arquivo .txt com uma URL HTTPS por linha.";
                    return;
                }
                foreach (var url in urls)
                    await LoadAddonAsync(url, false);
                StatusText.Text = "Lista importada. " + urls.Count + " URL(s) processada(s); consultando catálogos…";
                RefreshCatalogs();
            }
            catch (Exception ex)
            {
                StatusText.Text = "Não foi possível importar a lista: " + ShortError(ex.Message);
            }
        }

        private void AddonDiagnostics_Click(object sender, RoutedEventArgs e)
        {
            if (_addons.Count == 0)
            {
                StatusText.Text = "Nenhum add-on instalado. Use uma URL de Stremio Addon ou importe um .txt.";
                return;
            }
            var details = _addons.Select(a => a.Name + " (" + a.CatalogCount + " catálogo(s))").ToList();
            StatusText.Text = "Add-ons: " + string.Join(" | ", details);
        }

        private void Addon_ItemClick(object sender, ItemClickEventArgs e)
        {
            var addon = e.ClickedItem as AddonEntry;
            if (addon != null)
                StatusText.Text = addon.Name + " oferece " + addon.CatalogCount + " catálogo(s). Clique em Atualizar para consultar.";
        }

        private void SaveProfile_Click(object sender, RoutedEventArgs e)
        {
            var name = (ProfileBox.Text ?? "").Trim();
            if (string.IsNullOrWhiteSpace(name)) name = "Local";
            _profile = name;
            ApplicationData.Current.LocalSettings.Values["profile-name"] = _profile;
            LoadFavorites();
            StatusText.Text = "Perfil " + _profile + " selecionado. Favoritos ficam separados por perfil.";
        }

        private void Favorites_Click(object sender, RoutedEventArgs e)
        {
            _showFavorites = !_showFavorites;
            SectionTitle.Text = _showFavorites ? "Favoritos" : (_currentType == "movie" ? "Filmes" : "Séries");
            RefreshCatalogs();
        }

        private void OpenAddonManager_Click(object sender, RoutedEventArgs e)
        {
            AddonManagerPanel.Visibility = Visibility.Visible;
            if (AddonList.Items.Count > 0) FocusList(AddonList, true);
            else ManifestUrlBox.Focus(FocusState.Programmatic);
        }

        private void CloseAddonManager_Click(object sender, RoutedEventArgs e)
        {
            AddonManagerPanel.Visibility = Visibility.Collapsed;
            AddonButton.Focus(FocusState.Programmatic);
        }

        private void CloseDetails_Click(object sender, RoutedEventArgs e)
        {
            DetailsShell.Visibility = Visibility.Collapsed;
            MainShell.Visibility = Visibility.Visible;
            FocusList(CatalogList, false);
        }

        private void SearchBox_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key == VirtualKey.Enter)
            {
                Search_Click(sender, e);
                e.Handled = true;
            }
        }

        private void Search_Click(object sender, RoutedEventArgs e)
        {
            _searchQuery = (SearchBox.Text ?? "").Trim();
            SectionTitle.Text = string.IsNullOrWhiteSpace(_searchQuery) ? (_currentType == "movie" ? "Filmes" : "Séries") : "Busca: " + _searchQuery;
            RefreshCatalogs();
        }

        private void Favorite_Click(object sender, RoutedEventArgs e)
        {
            if (_selected == null)
            {
                StatusText.Text = "Selecione um filme ou série antes de favoritar.";
                return;
            }
            var key = _selected.Type + ":" + _selected.Id;
            if (!_favorites.Add(key)) _favorites.Remove(key);
            SaveFavorites();
            StatusText.Text = _favorites.Contains(key) ? "Adicionado aos favoritos." : "Removido dos favoritos.";
        }

        private void LoadFavorites()
        {
            _favorites.Clear();
            var value = ApplicationData.Current.LocalSettings.Values["favorites-" + _profile] as string;
            if (string.IsNullOrWhiteSpace(value)) return;
            try
            {
                foreach (var item in JsonArray.Parse(value))
                    if (item.ValueType == JsonValueType.String) _favorites.Add(item.GetString());
            }
            catch { }
        }

        private void SaveFavorites()
        {
            var values = new JsonArray();
            foreach (var favorite in _favorites) values.Add(JsonValue.CreateStringValue(favorite));
            ApplicationData.Current.LocalSettings.Values["favorites-" + _profile] = values.Stringify();
        }

        private async void OpenAddonLibrary_Click(object sender, RoutedEventArgs e)
        {
            var opened = await Windows.System.Launcher.LaunchUriAsync(new Uri("https://nuvioplugin.com/addons.html"));
            if (!opened)
                StatusText.Text = "Não foi possível abrir o diretório. Acesse nuvioplugin.com/addons.html em outro dispositivo e copie um manifesto Stremio compatível.";
        }

        private async Task LoadAddonAsync(string url, bool report)
        {
            url = NormalizeAddonUrl(url);
            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri) || (uri.Scheme != "https" && uri.Scheme != "http"))
            {
                StatusText.Text = "URL inválida. Use um endereço HTTP ou HTTPS de manifesto.";
                return;
            }
            if (_addons.Any(a => string.Equals(a.ManifestUrl, url, StringComparison.OrdinalIgnoreCase)))
            {
                StatusText.Text = "Esse manifesto já está adicionado.";
                return;
            }
            try
            {
                StatusText.Text = "Validando manifesto…";
                var json = await Client.GetStringAsync(uri);
                var manifest = JsonObject.Parse(json);
                var name = ReadString(manifest, "name", "Add-on sem nome");
                var catalogs = manifest.GetNamedArray("catalogs", new JsonArray());
                var addon = new AddonEntry { Name = name, ManifestUrl = url, Manifest = manifest, CatalogCount = catalogs.Count };
                _addons.Add(addon);
                SaveAddons();
                ManifestUrlBox.Text = "";
                if (catalogs.Count == 0)
                {
                    StatusText.Text = "Add-on adicionado, mas ele não declara catálogos. Ele pode fornecer apenas streams; adicione também um addon de catálogo/metadata.";
                    return;
                }
                StatusText.Text = report ? "Add-on adicionado. Consultando catálogos…" : "Manifesto restaurado: " + name;
                if (report)
                    RefreshCatalogs();
            }
            catch (Exception ex)
            {
                StatusText.Text = "Falha ao ler o manifesto: " + ex.Message;
            }
        }

        private void SaveAddons()
        {
            var urls = new JsonArray();
            foreach (var addon in _addons)
                urls.Add(JsonValue.CreateStringValue(addon.ManifestUrl));
            ApplicationData.Current.LocalSettings.Values["addon-manifests"] = urls.Stringify();
        }

        private void RemoveAddon_Click(object sender, RoutedEventArgs e)
        {
            var selected = AddonList.SelectedItem as AddonEntry;
            if (selected == null)
            {
                StatusText.Text = "Selecione um add-on para remover.";
                return;
            }
            _addons.Remove(selected);
            SaveAddons();
            StatusText.Text = "Add-on removido deste dispositivo.";
        }

        private void Movies_Click(object sender, RoutedEventArgs e)
        {
            _currentType = "movie";
            SectionTitle.Text = "Catálogos de filmes";
            RefreshCatalogs();
        }

        private void Series_Click(object sender, RoutedEventArgs e)
        {
            _currentType = "series";
            SectionTitle.Text = "Catálogos de séries";
            RefreshCatalogs();
        }

        private void Refresh_Click(object sender, RoutedEventArgs e) { RefreshCatalogs(); }

        private async void RefreshCatalogs()
        {
            _catalog.Clear();
            _streams.Clear();
            _selected = null;
            StatusText.Text = "Consultando catálogos…";
            var count = 0;
            var catalogDefinitions = 0;
            var failures = new List<string>();
            foreach (var addon in _addons)
            {
                try
                {
                    var catalogs = addon.Manifest.GetNamedArray("catalogs", new JsonArray());
                    catalogDefinitions += catalogs.Count;
                    foreach (var catalog in catalogs)
                    {
                        if (count >= 80) break;
                        if (catalog.ValueType != JsonValueType.Object) continue;
                        var item = catalog.GetObject();
                        var type = ReadString(item, "type", "");
                        var id = ReadString(item, "id", "");
                        if (type != _currentType || string.IsNullOrWhiteSpace(id)) continue;
                        var endpoint = BuildEndpoint(addon.ManifestUrl, "catalog/" + Uri.EscapeDataString(type) + "/" + Uri.EscapeDataString(id) + ".json");
                        if (!string.IsNullOrWhiteSpace(_searchQuery))
                            endpoint = new Uri(endpoint.ToString() + "?search=" + Uri.EscapeDataString(_searchQuery));
                        var responseText = await Client.GetStringAsync(endpoint);
                        var response = JsonObject.Parse(responseText);
                        var metas = response.GetNamedArray("metas", new JsonArray());
                        foreach (var value in metas)
                        {
                            if (value.ValueType != JsonValueType.Object) continue;
                            var meta = value.GetObject();
                            var metaId = ReadString(meta, "id", "");
                            if (string.IsNullOrWhiteSpace(metaId)) continue;
                            var metaType = ReadString(meta, "type", type);
                            if (!string.IsNullOrWhiteSpace(_searchQuery))
                            {
                                var metaName = ReadString(meta, "name", "");
                                var metaDescription = ReadString(meta, "description", "");
                                var searchable = (metaName + " " + metaDescription + " " + metaId).ToLowerInvariant();
                                if (searchable.IndexOf(_searchQuery.ToLowerInvariant(), StringComparison.Ordinal) < 0)
                                    continue;
                            }
                            if (_showFavorites && !_favorites.Contains(metaType + ":" + metaId)) continue;
                            var episodes = new List<EpisodeEntry>();
                            foreach (var videoValue in meta.GetNamedArray("videos", new JsonArray()))
                            {
                                if (videoValue.ValueType != JsonValueType.Object) continue;
                                var video = videoValue.GetObject();
                                var videoId = ReadString(video, "id", "");
                                if (string.IsNullOrWhiteSpace(videoId)) continue;
                                var season = ReadString(video, "season", "");
                                var episode = ReadString(video, "episode", "");
                                episodes.Add(new EpisodeEntry
                                {
                                    Id = videoId,
                                    Title = ReadString(video, "title", "Temporada " + season + " · Episódio " + episode),
                                    Season = season,
                                    Number = episode
                                });
                            }
                            _catalog.Add(new CatalogEntry
                            {
                                Id = metaId,
                                Type = metaType,
                                Name = ReadString(meta, "name", "Sem título"),
                                Description = ReadString(meta, "description", ReadString(meta, "releaseInfo", "")),
                                SourceName = addon.Name,
                                ManifestUrl = addon.ManifestUrl,
                                Poster = ReadString(meta, "poster", ReadString(meta, "background", "")),
                                Episodes = episodes
                            });
                            count++;
                            if (count >= 80) break;
                        }
                    }
                }
                catch (Exception ex)
                {
                    failures.Add(addon.Name + ": " + ShortError(ex.Message));
                }
            }
            if (count == 0)
            {
                var kind = _currentType == "movie" ? "filmes" : "séries";
                if (catalogDefinitions == 0)
                    StatusText.Text = "Nenhum item: os add-ons instalados não oferecem catálogo de " + kind + ". Adicione um Stremio Addon de catálogo/metadata; Plugins Nuvio Only não funcionam aqui.";
                else if (failures.Count > 0)
                    StatusText.Text = "Nenhum item retornado para " + kind + ". Verifique a URL do manifesto, a conexão e os detalhes: " + string.Join(" | ", failures);
                else
                    StatusText.Text = "Nenhum item foi retornado para " + kind + ". Esse catálogo pode exigir busca, gênero ou configuração adicional.";
            }
            else
            {
                StatusText.Text = count + " itens carregados. Use o D-pad para escolher um cartaz e pressione A/Enter." + (failures.Count > 0 ? " Alguns add-ons falharam: " + string.Join(" | ", failures) : "");
                FocusList(CatalogList, true);
            }
        }

        private void FocusList(ListView list, bool selectFirst)
        {
            if (list == null || list.Items.Count == 0) return;
            if (selectFirst && list.SelectedIndex < 0) list.SelectedIndex = 0;
            list.Focus(FocusState.Keyboard);
        }

        private void Catalog_ItemClick(object sender, ItemClickEventArgs e)
        {
            var selected = e.ClickedItem as CatalogEntry;
            if (selected != null) SelectCatalogAsync(selected);
        }

        private void CatalogCard_Click(object sender, RoutedEventArgs e)
        {
            var button = sender as Button;
            var selected = button == null ? null : button.Tag as CatalogEntry;
            if (selected != null) SelectCatalogAsync(selected);
        }

        private async void SelectCatalogAsync(CatalogEntry selected)
        {
            var isNewSelection = !object.ReferenceEquals(_selected, selected);
            _selected = selected;
            MainShell.Visibility = Visibility.Collapsed;
            DetailsShell.Visibility = Visibility.Visible;
            DetailsPoster.Source = string.IsNullOrWhiteSpace(selected.Poster) ? null : new BitmapImage(new Uri(selected.Poster));
            if (selected.Type == "series" && selected.Episodes.Count == 0)
                await PopulateEpisodesAsync(selected);
            if (isNewSelection)
                _selectedEpisodeId = selected.Episodes.Count > 0 ? selected.Episodes[0].Id : null;
            SelectedTitle.Text = selected.Name;
            SelectedDescription.Text = selected.Description;
            EpisodeBox.ItemsSource = selected.Episodes;
            EpisodeBox.Visibility = selected.Type == "series" && selected.Episodes.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            LoadEpisodeButton.Visibility = EpisodeBox.Visibility;
            if (isNewSelection && EpisodeBox.Visibility == Visibility.Visible && EpisodeBox.SelectedIndex < 0)
                EpisodeBox.SelectedIndex = 0;
            _streams.Clear();
            StatusText.Text = "Buscando streams nos add-ons configurados…";
            foreach (var addon in _addons)
            {
                try
                {
                    var streamId = string.IsNullOrWhiteSpace(_selectedEpisodeId) ? selected.Id : _selectedEpisodeId;
                    var endpoint = BuildEndpoint(addon.ManifestUrl, "stream/" + Uri.EscapeDataString(selected.Type) + "/" + Uri.EscapeDataString(streamId) + ".json");
                    var response = JsonObject.Parse(await Client.GetStringAsync(endpoint));
                    var streams = response.GetNamedArray("streams", new JsonArray());
                    foreach (var value in streams)
                    {
                        if (value.ValueType != JsonValueType.Object) continue;
                        var stream = value.GetObject();
                        var url = ReadString(stream, "url", "");
                        var title = ReadString(stream, "title", ReadString(stream, "name", "Stream"));
                        var language = ReadString(stream, "language", ReadString(stream, "lang", ""));
                        var quality = ReadString(stream, "quality", "");
                        var direct = Uri.TryCreate(url, UriKind.Absolute, out var streamUri) && (streamUri.Scheme == "http" || streamUri.Scheme == "https");
                        _streams.Add(new StreamEntry
                        {
                            Name = title + (string.IsNullOrWhiteSpace(quality) ? "" : " · " + quality),
                            Url = direct ? url : "",
                            Detail = direct ? addon.Name + (string.IsNullOrWhiteSpace(language) ? "" : " · " + language) + " · direto" : addon.Name + " · formato não suportado",
                            IsDirect = direct,
                            Language = language,
                            Quality = quality
                        });
                    }
                }
                catch
                {
                    // Add-ons often do not implement streams or do not support this title.
                }
            }
            StatusText.Text = _streams.Count == 0
                ? "Nenhum stream direto foi encontrado. Streams torrent/P2P e formatos específicos do Nuvio ainda não são suportados."
                : _streams.Count + " streams retornados. Use ←/→ no D-pad e pressione A/Enter no card desejado.";
            if (_streams.Count > 0)
                FocusList(StreamList, true);
        }

        private async Task PopulateEpisodesAsync(CatalogEntry selected)
        {
            foreach (var addon in _addons)
            {
                try
                {
                    var endpoint = BuildEndpoint(addon.ManifestUrl, "meta/series/" + Uri.EscapeDataString(selected.Id) + ".json");
                    var response = JsonObject.Parse(await Client.GetStringAsync(endpoint));
                    var meta = response.GetNamedObject("meta", response);
                    foreach (var videoValue in meta.GetNamedArray("videos", new JsonArray()))
                    {
                        if (videoValue.ValueType != JsonValueType.Object) continue;
                        var video = videoValue.GetObject();
                        var videoId = ReadString(video, "id", "");
                        if (string.IsNullOrWhiteSpace(videoId)) continue;
                        var season = ReadString(video, "season", "");
                        var episode = ReadString(video, "episode", "");
                        selected.Episodes.Add(new EpisodeEntry
                        {
                            Id = videoId,
                            Title = ReadString(video, "title", "Temporada " + season + " · Episódio " + episode),
                            Season = season,
                            Number = episode
                        });
                    }
                    if (selected.Episodes.Count > 0) return;
                }
                catch { }
            }
        }

        private void LoadEpisode_Click(object sender, RoutedEventArgs e)
        {
            var episode = EpisodeBox.SelectedItem as EpisodeEntry;
            if (episode == null || _selected == null) return;
            _selectedEpisodeId = episode.Id;
            SelectCatalogAsync(_selected);
        }

        private void Stream_ItemClick(object sender, ItemClickEventArgs e)
        {
            var selected = e.ClickedItem as StreamEntry;
            if (selected != null) PlayStreamAsync(selected);
        }

        private void StreamCard_Click(object sender, RoutedEventArgs e)
        {
            var button = sender as Button;
            var selected = button == null ? null : button.Tag as StreamEntry;
            if (selected != null) PlayStreamAsync(selected);
        }

        private async void PlayStreamAsync(StreamEntry selected)
        {
            if (!selected.IsDirect)
            {
                StatusText.Text = "Este stream não é direto (magnet/torrent, DRM ou headers). O player do Xbox não consegue iniciar este formato.";
                return;
            }
            try
            {
                _subtitleTimer.Stop();
                _subtitleCues.Clear();
                SubtitleOverlay.Text = "";
                SubtitlePanel.Visibility = Visibility.Collapsed;
                PlayerTitle.Text = _selected == null ? selected.Name : _selected.Name + " · " + selected.Name;
                MainShell.Visibility = Visibility.Collapsed;
                PlayerShell.Visibility = Visibility.Visible;
                Window.Current.CoreWindow.PointerCursor = null;
                Player.Source = MediaSource.CreateFromUri(new Uri(selected.Url));
                PlayerHint.Text = "Carregando vídeo…";
                Player.MediaPlayer.Play();
                StatusText.Text = "Reproduzindo: " + selected.Name;
                await LoadBrazilianPortugueseSubtitleAsync();
            }
            catch (Exception ex)
            {
                StatusText.Text = "Não foi possível iniciar a reprodução: " + ex.Message;
            }
        }

        private async Task LoadBrazilianPortugueseSubtitleAsync()
        {
            string bestUrl = null;
            string bestLanguage = "";
            var isExactBrazilian = false;
            if (_selected == null) return;

            foreach (var addon in _addons)
            {
                try
                {
                    var endpoint = BuildEndpoint(addon.ManifestUrl, "subtitles/" + Uri.EscapeDataString(_selected.Type) + "/" + Uri.EscapeDataString(_selected.Id) + ".json");
                    var response = JsonObject.Parse(await Client.GetStringAsync(endpoint));
                    var subtitles = response.GetNamedArray("subtitles", new JsonArray());
                    foreach (var value in subtitles)
                    {
                        if (value.ValueType != JsonValueType.Object) continue;
                        var item = value.GetObject();
                        var language = ReadString(item, "lang", "");
                        var url = ReadString(item, "url", "");
                        if (string.IsNullOrWhiteSpace(url) || !IsPortugueseSubtitle(language)) continue;
                        if (!Uri.TryCreate(url, UriKind.Absolute, out var subtitleUri))
                            subtitleUri = new Uri(new Uri(addon.ManifestUrl), url);
                        if (subtitleUri.Scheme != "http" && subtitleUri.Scheme != "https") continue;
                        var exact = IsBrazilianPortuguese(language);
                        if (bestUrl == null || (exact && !isExactBrazilian))
                        {
                            bestUrl = subtitleUri.ToString();
                            bestLanguage = language;
                            isExactBrazilian = exact;
                        }
                        if (exact) break;
                    }
                    if (isExactBrazilian) break;
                }
                catch
                {
                    // Subtitle providers may require extra metadata and can be unavailable for a title.
                }
            }

            if (bestUrl == null)
            {
                StatusText.Text = "Reproduzindo. Nenhum add-on retornou legenda em português para este título.";
                return;
            }
            try
            {
                var subtitleText = await Client.GetStringAsync(new Uri(bestUrl));
                _subtitleCues.Clear();
                _subtitleCues.AddRange(ParseSubtitleCues(subtitleText));
                if (_subtitleCues.Count == 0)
                {
                    StatusText.Text = "A legenda foi encontrada, mas o formato não pôde ser interpretado nesta versão.";
                    return;
                }
                SubtitlePanel.Visibility = Visibility.Visible;
                _subtitleTimer.Start();
                StatusText.Text = "Reproduzindo com legenda " + bestLanguage + " (seleção automática pt-BR).";
            }
            catch (Exception ex)
            {
                StatusText.Text = "Não foi possível carregar a legenda: " + ex.Message;
            }
        }

        private void SubtitleTimer_Tick(object sender, object e)
        {
            try
            {
                if (Player.MediaPlayer == null) return;
                var position = Player.MediaPlayer.PlaybackSession.Position;
                if (_selected != null && position.TotalSeconds >= 5)
                    ApplicationData.Current.LocalSettings.Values["progress-" + _profile + "-" + _selected.Type + ":" + _selected.Id] = position.TotalSeconds;
                var cue = _subtitleCues.FirstOrDefault(c => position >= c.Start && position < c.End);
                SubtitleOverlay.Text = cue == null ? "" : cue.Text;
                SubtitlePanel.Visibility = cue == null ? Visibility.Collapsed : Visibility.Visible;
            }
            catch
            {
                SubtitlePanel.Visibility = Visibility.Collapsed;
            }
        }

        private static bool IsBrazilianPortuguese(string language)
        {
            var value = (language ?? "").Trim().ToLowerInvariant();
            return value.Contains("pt-br") || value.Contains("pt_br") || value == "pob" || value.Contains("brazil") || value.Contains("brasil");
        }

        private static bool IsPortugueseSubtitle(string language)
        {
            var value = (language ?? "").Trim().ToLowerInvariant();
            return IsBrazilianPortuguese(value) || value == "pt" || value == "por" || value == "portuguese" || value == "português";
        }

        private static List<SubtitleCue> ParseSubtitleCues(string input)
        {
            var result = new List<SubtitleCue>();
            var normalized = (input ?? "").Replace("\r", "");
            var blocks = Regex.Split(normalized, @"\n\s*\n");
            var timingPattern = new Regex("(?<start>(?:\\d{1,2}:)?\\d{2}:\\d{2}[,.]\\d{1,3})\\s*-->\\s*(?<end>(?:\\d{1,2}:)?\\d{2}:\\d{2}[,.]\\d{1,3})");
            foreach (var block in blocks)
            {
                var lines = block.Split('\n');
                var timingLine = Array.FindIndex(lines, line => timingPattern.IsMatch(line));
                if (timingLine < 0) continue;
                var match = timingPattern.Match(lines[timingLine]);
                TimeSpan start;
                TimeSpan end;
                if (!TryParseSubtitleTimestamp(match.Groups["start"].Value, out start) || !TryParseSubtitleTimestamp(match.Groups["end"].Value, out end)) continue;
                var text = string.Join("\n", lines.Skip(timingLine + 1)).Trim();
                text = Regex.Replace(text, "<[^>]+>", "");
                text = System.Net.WebUtility.HtmlDecode(text);
                if (!string.IsNullOrWhiteSpace(text) && end > start)
                    result.Add(new SubtitleCue { Start = start, End = end, Text = text });
            }
            return result;
        }

        private static bool TryParseSubtitleTimestamp(string value, out TimeSpan timestamp)
        {
            timestamp = TimeSpan.Zero;
            var parts = value.Replace(',', '.').Split(':');
            if (parts.Length < 2 || parts.Length > 3) return false;
            var secondParts = parts[parts.Length - 1].Split('.');
            int hours = 0;
            int minutes;
            int seconds;
            int milliseconds = 0;
            if (!int.TryParse(parts.Length == 3 ? parts[0] : "0", out hours)) return false;
            if (!int.TryParse(parts.Length == 3 ? parts[1] : parts[0], out minutes)) return false;
            if (!int.TryParse(secondParts[0], out seconds)) return false;
            if (secondParts.Length > 1)
            {
                var fraction = (secondParts[1] + "000").Substring(0, 3);
                if (!int.TryParse(fraction, out milliseconds)) return false;
            }
            timestamp = new TimeSpan(hours, minutes, seconds).Add(TimeSpan.FromMilliseconds(milliseconds));
            return true;
        }

        private static Uri BuildEndpoint(string manifestUrl, string relativePath)
        {
            var manifestUri = new Uri(manifestUrl);
            var path = manifestUri.AbsolutePath;
            var slash = path.LastIndexOf('/');
            var basePath = slash >= 0 ? path.Substring(0, slash + 1) : "/";
            var baseUri = new UriBuilder(manifestUri.Scheme, manifestUri.Host, manifestUri.Port, basePath).Uri;
            return new Uri(baseUri, relativePath);
        }

        private static string NormalizeAddonUrl(string value)
        {
            var url = (value ?? "").Trim();
            if (!url.StartsWith("stremio://", StringComparison.OrdinalIgnoreCase)) return url;
            try
            {
                var stremio = new Uri(url);
                var query = stremio.Query ?? "";
                var marker = query.IndexOf("url=", StringComparison.OrdinalIgnoreCase);
                if (marker >= 0)
                    return Uri.UnescapeDataString(query.Substring(marker + 4).TrimStart('?'));
                var path = stremio.AbsolutePath.Trim('/');
                if (path.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                    return Uri.UnescapeDataString(path);
            }
            catch
            {
                // O fluxo abaixo exibirá a mensagem de URL inválida.
            }
            return url;
        }

        private static string ShortError(string message)
        {
            if (string.IsNullOrWhiteSpace(message)) return "erro desconhecido";
            message = message.Replace("\r", " ").Replace("\n", " ");
            return message.Length > 120 ? message.Substring(0, 120) + "…" : message;
        }

        private static string ReadString(JsonObject obj, string key, string fallback)
        {
            IJsonValue value;
            if (obj != null && obj.TryGetValue(key, out value))
            {
                if (value.ValueType == JsonValueType.String) return value.GetString();
                if (value.ValueType == JsonValueType.Number) return value.GetNumber().ToString(CultureInfo.InvariantCulture);
            }
            return fallback;
        }
    }

    public sealed class AddonEntry
    {
        public string Name { get; set; }
        public string ManifestUrl { get; set; }
        public JsonObject Manifest { get; set; }
        public int CatalogCount { get; set; }
    }

    public sealed class CatalogEntry
    {
        public string Id { get; set; }
        public string Type { get; set; }
        public string Name { get; set; }
        public string Description { get; set; }
        public string SourceName { get; set; }
        public string ManifestUrl { get; set; }
        public string Poster { get; set; }
        public List<EpisodeEntry> Episodes { get; set; } = new List<EpisodeEntry>();
    }

    public sealed class EpisodeEntry
    {
        public string Id { get; set; }
        public string Title { get; set; }
        public string Season { get; set; }
        public string Number { get; set; }
    }

    public sealed class StreamEntry
    {
        public string Name { get; set; }
        public string Url { get; set; }
        public string Detail { get; set; }
        public bool IsDirect { get; set; }
        public string Language { get; set; }
        public string Quality { get; set; }
    }

    public sealed class SubtitleCue
    {
        public TimeSpan Start { get; set; }
        public TimeSpan End { get; set; }
        public string Text { get; set; }
    }
}
