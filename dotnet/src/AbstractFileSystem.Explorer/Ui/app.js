/*
 * AFS-Explorer UI (framework-free, no build step required).
 * Talks to the host via UJMW (POST <service>/<Method> with named arguments, response { return, fault }).
 */
(function () {
  'use strict';

  // ------------------------------------------------------------------ helpers

  var $ = function (id) { return document.getElementById(id); };

  function el(tag, className, text) {
    var e = document.createElement(tag);
    if (className) { e.className = className; }
    if (text !== undefined && text !== null) { e.textContent = text; }
    return e;
  }

  // UJMW/Newtonsoft may deliver PascalCase or camelCase -> normalize to camelCase (but keep dictionary keys)
  function normalizeKeys(value, keepKeys) {
    if (Array.isArray(value)) {
      return value.map(function (v) { return normalizeKeys(v, false); });
    }
    if (value === null || typeof value !== 'object') {
      return value;
    }
    var result = {};
    Object.keys(value).forEach(function (key) {
      var newKey = keepKeys ? key : key.charAt(0).toLowerCase() + key.substring(1);
      result[newKey] = normalizeKeys(value[key], newKey === 'settings');
    });
    return result;
  }

  function call(service, method, args) {
    return fetch('api/' + service + '/' + method, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(args || {})
    }).then(function (response) {
      if (!response.ok) {
        return response.text().then(function (t) {
          throw new Error('HTTP ' + response.status + (t ? ': ' + t : ''));
        });
      }
      return response.json();
    }).then(function (wrapper) {
      wrapper = wrapper || {};
      var fault = wrapper.fault !== undefined ? wrapper.fault : wrapper.Fault;
      if (fault) {
        throw new Error(fault);
      }
      var ret = wrapper['return'] !== undefined ? wrapper['return'] : wrapper.Return;
      return normalizeKeys(ret, false);
    });
  }

  var api = {
    hostInfo: function () { return call('explorer', 'GetHostInfo', {}); },
    list: function (path) { return call('explorer', 'ListDirectory', { path: path }); },
    listQuick: function (path) { return call('explorer', 'ListDirectoryQuick', { path: path }); },
    details: function (filePaths, directoryPaths) { return call('explorer', 'LoadEntryDetails', { filePaths: filePaths, directoryPaths: directoryPaths }); },
    subDirs: function (path) { return call('explorer', 'ListSubDirectories', { path: path }); },
    search: function (path, pattern) { return call('explorer', 'Search', { path: path, namePattern: pattern, limit: 1000 }); },
    mkdir: function (parentPath, name) { return call('explorer', 'CreateDirectory', { parentPath: parentPath, name: name }); },
    rename: function (path, newName) { return call('explorer', 'Rename', { path: path, newName: newName }); },
    move: function (paths, target) { return call('explorer', 'Move', { sourcePaths: paths, targetDirectory: target }); },
    copy: function (paths, target) { return call('explorer', 'Copy', { sourcePaths: paths, targetDirectory: target }); },
    del: function (paths) { return call('explorer', 'Delete', { paths: paths }); },
    menuItems: function (paths) { return call('explorer', 'GetContextMenuItems', { paths: paths }); },
    exec: function (commandId, paths) { return call('explorer', 'ExecuteCommand', { commandId: commandId, paths: paths }); },
    open: function (path) { return call('explorer', 'Open', { path: path }); },
    reveal: function (path) { return call('explorer', 'RevealInOsExplorer', { path: path }); },
    dragOut: function (paths) { return call('explorer', 'BeginNativeDragOut', { paths: paths }); },
    osClipboard: function (paths) { return call('explorer', 'CopyToOsClipboard', { paths: paths }); },
    openExternalUrl: function (url) { return call('explorer', 'OpenExternalUrl', { url: url }); },
    providerTypes: function () { return call('mounts', 'GetProviderTypes', {}); },
    mountPoints: function () { return call('mounts', 'GetMountPoints', {}); },
    saveMountPoints: function (mountPoints) { return call('mounts', 'SaveMountPoints', { mountPoints: mountPoints }); }
  };

  function joinPath(dir, name) { return dir === '/' ? '/' + name : dir + '/' + name; }

  function parentPath(path) {
    var i = path.lastIndexOf('/');
    return i <= 0 ? '/' : path.substring(0, i);
  }

  function nameOf(path) { return path === '/' ? '' : path.substring(path.lastIndexOf('/') + 1); }

  function isSameOrBelow(path, base) {
    if (base === '/') { return true; }
    var p = path.toLowerCase(), b = base.toLowerCase();
    return p === b || p.indexOf(b + '/') === 0;
  }

  function formatSize(bytes) {
    if (bytes < 1024) { return bytes + ' B'; }
    var units = ['KB', 'MB', 'GB', 'TB'];
    var value = bytes / 1024, i = 0;
    while (value >= 1024 && i < units.length - 1) { value /= 1024; i++; }
    return (value < 10 ? value.toFixed(1) : Math.round(value)) + ' ' + units[i];
  }

  function formatTime(iso) {
    if (!iso) { return ''; }
    var d = new Date(iso);
    if (isNaN(d.getTime())) { return iso; }
    var pad = function (n) { return n < 10 ? '0' + n : '' + n; };
    return d.getFullYear() + '-' + pad(d.getMonth() + 1) + '-' + pad(d.getDate()) + ' ' + pad(d.getHours()) + ':' + pad(d.getMinutes());
  }

  function extensionOf(name) {
    var i = name.lastIndexOf('.');
    return i > 0 ? name.substring(i + 1).toLowerCase() : '';
  }

  function typeOf(entry) {
    if (entry.isMountPoint) { return 'Mount'; }
    if (entry.isDirectory) { return entry.isVirtual ? 'Virtual folder' : 'Folder'; }
    var ext = extensionOf(entry.name);
    return ext ? ext.toUpperCase() + ' file' : 'File';
  }

  var genericIcons = {
    folder: '\uD83D\uDCC1', mount: '\uD83D\uDDC4', virtual: '\uD83D\uDCC2',
    image: '\uD83D\uDDBC', text: '\uD83D\uDCC4', archive: '\uD83D\uDCE6', audio: '\uD83C\uDFB5',
    video: '\uD83C\uDFAC', code: '\uD83D\uDCDD', pdf: '\uD83D\uDCD5', exe: '\u2699', file: '\uD83D\uDCC4'
  };

  var extensionGroups = {
    image: 'png jpg jpeg gif bmp svg webp ico tif tiff',
    archive: 'zip 7z rar gz tar tgz bz2 xz nupkg',
    audio: 'mp3 wav flac ogg m4a',
    video: 'mp4 mkv avi mov webm wmv',
    code: 'cs js ts json xml html htm css sql ps1 py java c cpp h csproj sln md yml yaml',
    pdf: 'pdf',
    exe: 'exe dll msi bat cmd'
  };

  function genericIconOf(entry) {
    if (entry.isMountPoint) { return providerFolderIconOf(entry) ? genericIcons.folder : genericIcons.mount; }
    if (entry.isDirectory) { return entry.isVirtual ? genericIcons.virtual : genericIcons.folder; }
    var ext = extensionOf(entry.name);
    for (var group in extensionGroups) {
      if ((' ' + extensionGroups[group] + ' ').indexOf(' ' + ext + ' ') >= 0) { return genericIcons[group]; }
    }
    return genericIcons.file;
  }

  // provider specific folder icons (AfsProviderTypeDescriptor.RootFolderIcon / SubFolderIcon):
  // an overlay is drawn onto the original folder symbol, otherwise the image replaces it completely
  function applyProviderTypes(providerTypes) {
    var icons = {};
    (providerTypes || []).forEach(function (p) {
      if (p && p.providerType && (p.rootFolderIcon || p.subFolderIcon)) {
        icons[p.providerType] = { root: p.rootFolderIcon || null, sub: p.subFolderIcon || null };
      }
    });
    state.providerFolderIcons = icons;
  }

  function providerFolderIconOf(entry) {
    if (!entry.isDirectory || entry.isVirtual || !entry.providerType) { return null; }
    var icons = state.providerFolderIcons[entry.providerType];
    if (!icons) { return null; }
    var icon = entry.isMountPoint ? icons.root : icons.sub;
    return icon && icon.imageUrl ? icon : null;
  }

  function appendOverlay(span, providerIcon, className) {
    if (!providerIcon || !providerIcon.isOverlay) { return; }
    var overlay = document.createElement('img');
    overlay.className = className;
    overlay.src = providerIcon.imageUrl;
    overlay.draggable = false;
    overlay.onerror = function () { overlay.remove(); };
    span.appendChild(overlay);
  }

  function createIcon(entry) {
    var span = el('span', 'icon');
    var providerIcon = providerFolderIconOf(entry);
    var fallback = function () { span.textContent = genericIconOf(entry); appendOverlay(span, providerIcon, 'icon-overlay'); };
    if (providerIcon && !providerIcon.isOverlay) {
      var providerImg = document.createElement('img');
      providerImg.src = providerIcon.imageUrl;
      providerImg.draggable = false;
      providerImg.onerror = function () { span.textContent = genericIconOf(entry); };
      span.appendChild(providerImg);
      return span;
    }
    if (entry.iconKey && state.hostInfo && state.hostInfo.supportsNativeIcons) {
      var img = document.createElement('img');
      img.src = 'content/icon?size=16&key=' + encodeURIComponent(entry.iconKey);
      img.draggable = false;
      img.onerror = fallback;
      span.appendChild(img);
      appendOverlay(span, providerIcon, 'icon-overlay');
    } else {
      fallback();
    }
    return span;
  }

  // ------------------------------------------------------------------ state

  var state = {
    hostInfo: null,
    providerFolderIcons: {}, // provider type -> { root, sub } (see applyProviderTypes)
    currentPath: '/',
    entries: [],
    view: [],
    selection: {},
    focusIndex: -1,
    anchorIndex: -1,
    history: [],
    historyIndex: -1,
    sortKey: 'name',
    sortDesc: false,
    searchMode: false,
    clipboard: null, // { mode: 'copy' | 'cut', paths: [] }
    treeSelectedPath: '/',
    expanded: { '/': true },
    typeAhead: '',
    typeAheadTimer: null,
    viewMode: 'details', // 'details' | 'thumbs'
    thumbSize: 96,
    listGeneration: 0 // incremented on every (re)load -> stale detail responses are ignored
  };

  // ------------------------------------------------------------------ view mode (per folder)

  // Folder-specific view settings are only persisted when the user explicitly switches the view
  // mode or zooms. Folders without own settings inherit the currently effective settings.
  var viewSettingsStorageKey = 'afs.viewSettings';
  var thumbSizeMin = 32, thumbSizeMax = 256, thumbSizeStep = 16;
  var viewSettingsSaveTimer = null;

  function loadViewSettings() {
    try {
      var raw = localStorage.getItem(viewSettingsStorageKey);
      var parsed = raw ? JSON.parse(raw) : null;
      return parsed && typeof parsed === 'object' ? parsed : {};
    } catch (e) {
      return {};
    }
  }

  function viewSettingsOf(path) {
    var stored = loadViewSettings()[path.toLowerCase()];
    if (!stored || (stored.mode !== 'details' && stored.mode !== 'thumbs')) { return null; }
    var size = parseInt(stored.thumbSize, 10);
    if (isNaN(size)) { size = state.thumbSize; }
    return { mode: stored.mode, thumbSize: Math.max(thumbSizeMin, Math.min(thumbSizeMax, size)) };
  }

  function nearestViewSettingsOf(path) {
    var current = path;
    while (true) {
      var found = viewSettingsOf(current);
      if (found || current === '/') { return found; }
      current = parentPath(current);
    }
  }

  function persistViewSettings(delayed) {
    var path = state.currentPath;
    var mode = state.viewMode, size = state.thumbSize;
    clearTimeout(viewSettingsSaveTimer);
    var save = function () {
      var all = loadViewSettings();
      all[path.toLowerCase()] = { mode: mode, thumbSize: size };
      try { localStorage.setItem(viewSettingsStorageKey, JSON.stringify(all)); } catch (e) { /* storage unavailable -> session only */ }
    };
    if (delayed) { viewSettingsSaveTimer = setTimeout(save, 400); } else { save(); }
  }

  // called on navigation: own settings win, otherwise the current settings are inherited (not persisted!)
  function adoptViewSettingsFor(path, isInitial) {
    var settings = isInitial ? nearestViewSettingsOf(path) : viewSettingsOf(path);
    if (settings) {
      state.viewMode = settings.mode;
      state.thumbSize = settings.thumbSize;
    }
    applyViewModeToDom();
  }

  function applyViewModeToDom() {
    var table = document.querySelector('table.list');
    table.classList.toggle('thumbs', state.viewMode === 'thumbs');
    $('listPane').style.setProperty('--thumb-size', state.thumbSize + 'px');
    $('btnViewDetails').classList.toggle('active', state.viewMode === 'details');
    $('btnViewThumbs').classList.toggle('active', state.viewMode === 'thumbs');
  }

  function setViewMode(mode) {
    if (state.viewMode === mode) { return; }
    state.viewMode = mode;
    applyViewModeToDom();
    renderList();
    scrollToFocus();
    persistViewSettings(false);
  }

  function setThumbSize(size) {
    size = Math.max(thumbSizeMin, Math.min(thumbSizeMax, size));
    if (size === state.thumbSize) { return; }
    state.thumbSize = size;
    applyViewModeToDom();
    renderList();
    scrollToFocus();
    persistViewSettings(true);
  }

  // Ctrl+wheel: zooms the thumbnails; zooming below the minimum switches to details and vice versa
  function onListWheel(e) {
    if (!e.ctrlKey) { return; }
    e.preventDefault();
    var zoomIn = e.deltaY < 0;
    if (state.viewMode === 'details') {
      if (zoomIn) {
        state.thumbSize = thumbSizeMin;
        setViewMode('thumbs');
      }
      return;
    }
    if (!zoomIn && state.thumbSize <= thumbSizeMin) {
      setViewMode('details');
      return;
    }
    setThumbSize(state.thumbSize + (zoomIn ? thumbSizeStep : -thumbSizeStep));
  }

  function thumbColumnCount() {
    if (state.viewMode !== 'thumbs') { return 1; }
    var rows = $('listBody').children;
    if (rows.length === 0) { return 1; }
    var top = rows[0].offsetTop, count = 0;
    for (var i = 0; i < rows.length && rows[i].offsetTop === top; i++) { count++; }
    return Math.max(1, count);
  }

  var thumbnailExtensions = ' png jpg jpeg gif bmp svg webp ico ';

  function createThumb(entry) {
    var span = el('span', 'thumb');
    var providerIcon = providerFolderIconOf(entry);
    var fallback = function () {
      span.className = 'thumb';
      span.textContent = genericIconOf(entry);
      appendOverlay(span, providerIcon, 'thumb-overlay');
    };
    if (providerIcon && !providerIcon.isOverlay) {
      var providerImg = document.createElement('img');
      providerImg.src = providerIcon.imageUrl;
      providerImg.draggable = false;
      providerImg.onerror = fallback;
      span.classList.add('thumb-fill');
      span.appendChild(providerImg);
      return span;
    }
    var useImage = !entry.isDirectory && thumbnailExtensions.indexOf(' ' + extensionOf(entry.name) + ' ') >= 0;
    var useNativeIcon = !useImage && entry.iconKey && state.hostInfo && state.hostInfo.supportsNativeIcons;
    if (useImage || useNativeIcon) {
      var img = document.createElement('img');
      img.loading = 'lazy';
      img.draggable = false;
      if (useImage) {
        img.src = 'content/download?inline=1&path=' + encodeURIComponent(entry.path);
      } else {
        var requestedSize = Math.min(256, state.thumbSize);
        img.src = 'content/icon?size=' + requestedSize + '&key=' + encodeURIComponent(entry.iconKey);
        // the host never scales icons up: low-resolution icons are shown unscaled on top of
        // a large generic symbol (instead of a blurred zoom), all others fill the tile
        img.onload = function () {
          if (img.naturalWidth > 0 && img.naturalWidth < requestedSize * 0.75) {
            span.classList.add('thumb-lowres');
            span.insertBefore(el('span', 'thumb-backdrop', genericIconOf(entry)), img);
          } else {
            span.classList.add('thumb-fill');
          }
        };
      }
      img.onerror = fallback;
      span.appendChild(img);
      appendOverlay(span, providerIcon, 'thumb-overlay');
    } else {
      fallback();
    }
    return span;
  }

  // ------------------------------------------------------------------ status

  var statusTimer = null;

  function setStatus(message, isError) {
    var s = $('statusMessage');
    s.textContent = message || '';
    s.className = 'status-message' + (isError ? ' error' : '');
    clearTimeout(statusTimer);
    if (message && !isError) {
      statusTimer = setTimeout(function () { s.textContent = ''; }, 4000);
    }
  }

  function updateStatusCounts() {
    var selected = selectedEntries();
    var folders = state.view.filter(function (e) { return e.isDirectory; }).length;
    $('statusLeft').textContent = state.view.length + ' items (' + folders + ' folders)';
    if (selected.length > 0) {
      var size = selected.reduce(function (sum, e) { return sum + (e.isDirectory ? 0 : (e.sizeBytes || 0)); }, 0);
      $('statusRight').textContent = selected.length + ' selected' + (size > 0 ? ' \u00B7 ' + formatSize(size) : '');
    } else {
      $('statusRight').textContent = state.hostInfo ? state.hostInfo.hostDisplayName + ' \u00B7 ' + state.hostInfo.shellProviderName : '';
    }
  }

  function handleResult(result, successText) {
    if (result && result.errors && result.errors.length > 0) {
      showErrors(result.errors);
    } else if (successText) {
      setStatus(successText);
    }
    return result;
  }

  function handleError(err) {
    setStatus(err && err.message ? err.message : String(err), true);
  }

  // ------------------------------------------------------------------ navigation

  var hasNavigated = false;

  function navigate(path, addToHistory) {
    path = path || '/';
    if (addToHistory !== false) {
      state.history = state.history.slice(0, state.historyIndex + 1);
      state.history.push(path);
      state.historyIndex = state.history.length - 1;
    }
    state.currentPath = path;
    state.searchMode = false;
    $('searchInput').value = '';
    adoptViewSettingsFor(path, !hasNavigated);
    hasNavigated = true;
    return reload(null).then(function () {
      revealInTree(path);
    });
  }

  function reload(pathsToSelect) {
    var path = state.currentPath;
    var generation = ++state.listGeneration;
    renderBreadcrumb();
    updateNavButtons();
    return api.listQuick(path).then(function (entries) {
      if (path !== state.currentPath || generation !== state.listGeneration) { return; }
      state.entries = entries || [];
      applyView(pathsToSelect);
      if (sortRequiresDetails()) {
        return loadAllPendingDetails(generation).then(function () {
          if (generation !== state.listGeneration) { return; }
          applyView(selectedPaths().length ? selectedPaths() : pathsToSelect);
        });
      }
    }).catch(function (err) {
      state.entries = [];
      applyView(null);
      handleError(err);
    });
  }

  function refreshAll(pathsToSelect) {
    refreshTreeNode(state.currentPath);
    if (state.searchMode) {
      return runSearch();
    }
    return reload(pathsToSelect);
  }

  function updateNavButtons() {
    $('btnBack').disabled = state.historyIndex <= 0;
    $('btnForward').disabled = state.historyIndex >= state.history.length - 1;
    $('btnUp').disabled = state.currentPath === '/';
  }

  function goBack() {
    if (state.historyIndex > 0) { state.historyIndex--; navigate(state.history[state.historyIndex], false); }
  }

  function goForward() {
    if (state.historyIndex < state.history.length - 1) { state.historyIndex++; navigate(state.history[state.historyIndex], false); }
  }

  function goUp() {
    if (state.currentPath !== '/') {
      var previous = state.currentPath;
      navigate(parentPath(previous)).then(function () { selectPaths([previous]); });
    }
  }

  // ------------------------------------------------------------------ breadcrumb / address

  function renderBreadcrumb() {
    var bc = $('breadcrumb');
    bc.innerHTML = '';
    var segments = state.currentPath === '/' ? [] : state.currentPath.substring(1).split('/');
    var root = el('span', 'crumb', '\u2302');
    root.title = '/';
    root.onclick = function (e) { e.stopPropagation(); navigate('/'); };
    attachDropTarget(root, function () { return '/'; });
    bc.appendChild(root);
    var acc = '';
    segments.forEach(function (segment) {
      acc += '/' + segment;
      var target = acc;
      bc.appendChild(el('span', 'sep', '\u203A'));
      var crumb = el('span', 'crumb', segment);
      crumb.onclick = function (e) { e.stopPropagation(); navigate(target); };
      attachDropTarget(crumb, function () { return target; });
      bc.appendChild(crumb);
    });
    if (state.searchMode) {
      bc.appendChild(el('span', 'sep', '\u203A'));
      bc.appendChild(el('span', 'crumb', 'Search: ' + $('searchInput').value));
    }
  }

  function editAddress() {
    var input = $('addressInput');
    $('breadcrumb').classList.add('hidden');
    input.classList.remove('hidden');
    input.value = state.currentPath;
    input.focus();
    input.select();
  }

  function endEditAddress(apply) {
    var input = $('addressInput');
    if (input.classList.contains('hidden')) { return; }
    input.classList.add('hidden');
    $('breadcrumb').classList.remove('hidden');
    if (apply) {
      var value = input.value.trim().replace(/\\/g, '/');
      if (value.charAt(0) !== '/') { value = '/' + value; }
      if (value.length > 1) { value = value.replace(/\/+$/, ''); }
      navigate(value);
    }
    $('listPane').focus();
  }

  // ------------------------------------------------------------------ search

  var searchTimer = null;

  function runSearch() {
    var pattern = $('searchInput').value.trim();
    if (!pattern) {
      state.searchMode = false;
      return reload(null);
    }
    state.searchMode = true;
    state.listGeneration++;
    renderBreadcrumb();
    setStatus('Searching...');
    var path = state.currentPath;
    return api.search(path, pattern).then(function (entries) {
      if (!state.searchMode || path !== state.currentPath) { return; }
      state.entries = entries || [];
      applyView(null);
      setStatus(state.entries.length + ' results');
    }).catch(handleError);
  }

  // ------------------------------------------------------------------ list view

  function sortEntries(entries) {
    var key = state.sortKey, desc = state.sortDesc ? -1 : 1;
    return entries.slice().sort(function (a, b) {
      if (a.isDirectory !== b.isDirectory) { return a.isDirectory ? -1 : 1; }
      var r = 0;
      if (key === 'size') { r = (a.sizeBytes || 0) - (b.sizeBytes || 0); }
      else if (key === 'time') { r = (a.timeOfLastWrite || '').localeCompare(b.timeOfLastWrite || ''); }
      else if (key === 'type') { r = typeOf(a).localeCompare(typeOf(b)); }
      if (r === 0) { r = a.name.localeCompare(b.name, undefined, { numeric: true, sensitivity: 'base' }); }
      return r * desc;
    });
  }

  function applyView(pathsToSelect) {
    var previousFocusPath = state.focusIndex >= 0 && state.view[state.focusIndex] ? state.view[state.focusIndex].path : null;
    state.view = sortEntries(state.entries);
    state.selection = {};
    state.focusIndex = -1;
    state.anchorIndex = -1;
    if (pathsToSelect && pathsToSelect.length) {
      selectPaths(pathsToSelect, true);
    } else if (previousFocusPath) {
      var idx = indexOfPath(previousFocusPath);
      if (idx >= 0) { state.focusIndex = idx; }
    }
    renderList();
  }

  function indexOfPath(path) {
    var lower = path.toLowerCase();
    for (var i = 0; i < state.view.length; i++) {
      if (state.view[i].path.toLowerCase() === lower) { return i; }
    }
    return -1;
  }

  function selectPaths(paths, skipRender) {
    state.selection = {};
    var last = -1;
    paths.forEach(function (p) {
      var i = indexOfPath(p);
      if (i >= 0) { state.selection[i] = true; last = i; }
    });
    if (last >= 0) { state.focusIndex = last; state.anchorIndex = last; }
    if (!skipRender) { renderList(); scrollToFocus(); }
  }

  function selectedEntries() {
    return state.view.filter(function (e, i) { return state.selection[i]; });
  }

  function selectedPaths() {
    return selectedEntries().map(function (e) { return e.path; });
  }

  function renderList() {
    var body = $('listBody');
    body.innerHTML = '';
    var cutPaths = state.clipboard && state.clipboard.mode === 'cut' ? state.clipboard.paths : [];
    var fragment = document.createDocumentFragment();
    state.view.forEach(function (entry, index) {
      fragment.appendChild(createRow(entry, index, cutPaths));
    });
    body.appendChild(fragment);

    $('emptyHint').classList.toggle('hidden', state.view.length > 0);

    document.querySelectorAll('table.list thead th').forEach(function (th) {
      var sorted = th.dataset.sort === state.sortKey;
      th.classList.toggle('sorted', sorted);
      th.classList.toggle('desc', sorted && state.sortDesc);
    });

    updateStatusCounts();
    scheduleDetailLoading();
  }

  function createRow(entry, index, cutPaths) {
    var tr = document.createElement('tr');
    tr.dataset.index = index;
    if (state.selection[index]) { tr.classList.add('selected'); }
    if (index === state.focusIndex) { tr.classList.add('focused'); }
    if (cutPaths.indexOf(entry.path) >= 0) { tr.classList.add('cut'); }
    if (entry.detailsPending) { tr.classList.add('pending'); }
    tr.draggable = true;

    if (state.viewMode === 'thumbs') {
      var thumbCell = el('td', 'thumb-cell');
      thumbCell.title = entry.name;
      thumbCell.appendChild(createThumb(entry));
      thumbCell.appendChild(el('span', 'name', entry.name));
      tr.appendChild(thumbCell);
      if (entry.isDirectory) {
        attachDropTarget(tr, function () { return entry.path; });
      }
      return tr;
    }

    var nameCell = el('td', 'name-cell');
    nameCell.appendChild(createIcon(entry));
    nameCell.appendChild(el('span', 'name', entry.name));
    if (state.searchMode) {
      var location = el('span', 'badge', parentPath(entry.path));
      nameCell.appendChild(location);
    } else if (entry.isMountPoint) {
      nameCell.appendChild(el('span', 'badge', 'mount'));
    }
    if (entry.isReadOnly && !entry.isVirtual) {
      nameCell.appendChild(el('span', 'badge', 'read-only'));
    }
    tr.appendChild(nameCell);
    tr.appendChild(el('td', 'dim', formatTime(entry.timeOfLastWrite)));
    tr.appendChild(el('td', 'dim', typeOf(entry)));
    tr.appendChild(el('td', 'dim size', entry.isDirectory || entry.detailsPending ? '' : formatSize(entry.sizeBytes || 0)));

    if (entry.isDirectory) {
      attachDropTarget(tr, function () { return entry.path; });
    }
    return tr;
  }

  // ------------------------------------------------------------------ deferred details (viewport driven, in bulk)

  // The quick listing only contains names. Details (size, timestamps, native icons) are loaded in bulk,
  // but only for the rows which are currently visible (plus some prefetch around the viewport).
  var detailBatchSize = 150;
  var detailPrefetchViewports = 1;
  var detailTimer = null;
  var detailRequestRunning = false;

  function nativeIconsSupported() {
    return !!(state.hostInfo && state.hostInfo.supportsNativeIcons);
  }

  function needsDetailRequest(entry) {
    if (!entry.detailsPending) { return false; }
    if (entry.isDirectory && !nativeIconsSupported()) {
      // directories only receive icons as details -> nothing to load without native icons
      entry.detailsPending = false;
      return false;
    }
    return true;
  }

  function scheduleDetailLoading() {
    clearTimeout(detailTimer);
    detailTimer = setTimeout(loadVisibleDetails, 60);
  }

  function firstRowIndexBelow(rows, y) {
    var low = 0, high = rows.length - 1, result = rows.length;
    while (low <= high) {
      var mid = (low + high) >> 1;
      if (rows[mid].getBoundingClientRect().bottom >= y) { result = mid; high = mid - 1; } else { low = mid + 1; }
    }
    return result;
  }

  function visibleDetailCandidates() {
    var rows = $('listBody').children;
    if (rows.length === 0 || rows.length !== state.view.length) { return []; }
    var paneRect = $('listPane').getBoundingClientRect();
    var margin = paneRect.height * detailPrefetchViewports;
    var top = paneRect.top - margin, bottom = paneRect.bottom + margin;
    var candidates = [];
    var first = firstRowIndexBelow(rows, paneRect.top);

    // first the really visible rows, afterwards the prefetch zone (below, then above)
    for (var i = first; i < rows.length && candidates.length < detailBatchSize; i++) {
      if (rows[i].getBoundingClientRect().top > bottom) { break; }
      if (needsDetailRequest(state.view[i])) { candidates.push(state.view[i]); }
    }
    for (var j = first - 1; j >= 0 && candidates.length < detailBatchSize; j--) {
      if (rows[j].getBoundingClientRect().bottom < top) { break; }
      if (needsDetailRequest(state.view[j])) { candidates.push(state.view[j]); }
    }
    return candidates;
  }

  function requestDetails(entries, generation) {
    var filePaths = [], directoryPaths = [];
    entries.forEach(function (e) { (e.isDirectory ? directoryPaths : filePaths).push(e.path); });
    return api.details(filePaths, directoryPaths).then(function (details) {
      if (generation !== state.listGeneration) { return; }
      mergeDetails(entries, details || []);
    }).catch(function () {
      // details are optional -> keep the entries as they are (and do not retry endlessly)
      entries.forEach(function (e) { e.detailsPending = false; });
    });
  }

  function loadVisibleDetails() {
    if (detailRequestRunning) { return; }
    var candidates = visibleDetailCandidates();
    if (candidates.length === 0) { return; }
    var generation = state.listGeneration;
    detailRequestRunning = true;
    requestDetails(candidates, generation).then(function () {
      detailRequestRunning = false;
      // the viewport might have more pending rows (or the user scrolled meanwhile)
      scheduleDetailLoading();
    });
  }

  // used when sorting depends on details (size/time): loads everything which is still pending
  function loadAllPendingDetails(generation) {
    var pending = state.entries.filter(needsDetailRequest);
    if (pending.length === 0) { return Promise.resolve(); }
    setStatus('Loading details...');
    var index = 0;
    function next() {
      if (generation !== state.listGeneration || index >= pending.length) {
        setStatus('');
        return Promise.resolve();
      }
      var batch = pending.slice(index, index + detailBatchSize * 4);
      index += batch.length;
      return requestDetails(batch, generation).then(next);
    }
    return next();
  }

  function sortRequiresDetails() {
    return state.sortKey === 'size' || state.sortKey === 'time';
  }

  function mergeDetails(requestedEntries, details) {
    var byPath = {};
    details.forEach(function (d) { byPath[d.path.toLowerCase()] = d; });
    var changed = [];
    requestedEntries.forEach(function (entry) {
      var d = byPath[entry.path.toLowerCase()];
      if (d) {
        entry.sizeBytes = d.sizeBytes;
        entry.timeOfLastWrite = d.timeOfLastWrite;
        if (d.mimeType) { entry.mimeType = d.mimeType; }
        entry.iconKey = d.iconKey;
        if (d.providerType) { entry.providerType = d.providerType; }
      }
      entry.detailsPending = false;
      changed.push(entry);
    });
    updateRowsOf(changed);
  }

  function updateRowsOf(entries) {
    var body = $('listBody');
    var rows = body.children;
    if (rows.length !== state.view.length) { return; }
    var cutPaths = state.clipboard && state.clipboard.mode === 'cut' ? state.clipboard.paths : [];
    entries.forEach(function (entry) {
      var index = state.view.indexOf(entry);
      if (index < 0) { return; }
      var oldRow = rows[index];
      if (oldRow.querySelector('input.inline-rename')) { return; }
      body.replaceChild(createRow(entry, index, cutPaths), oldRow);
    });
    updateStatusCounts();
  }

  function updateRowClasses() {
    var rows = $('listBody').children;
    for (var i = 0; i < rows.length; i++) {
      rows[i].classList.toggle('selected', !!state.selection[i]);
      rows[i].classList.toggle('focused', i === state.focusIndex);
    }
    updateStatusCounts();
  }

  function scrollToFocus() {
    var row = $('listBody').children[state.focusIndex];
    if (row) { row.scrollIntoView({ block: 'nearest' }); }
  }

  function rowIndexFromEvent(e) {
    var tr = e.target.closest ? e.target.closest('#listBody tr') : null;
    return tr ? parseInt(tr.dataset.index, 10) : -1;
  }

  function clickSelect(index, e) {
    if (index < 0) {
      if (!e.ctrlKey && !e.shiftKey) { state.selection = {}; }
    } else if (e.shiftKey) {
      var anchor = state.anchorIndex >= 0 ? state.anchorIndex : index;
      if (!e.ctrlKey) { state.selection = {}; }
      var from = Math.min(anchor, index), to = Math.max(anchor, index);
      for (var i = from; i <= to; i++) { state.selection[i] = true; }
      state.focusIndex = index;
    } else if (e.ctrlKey || e.metaKey) {
      if (state.selection[index]) { delete state.selection[index]; } else { state.selection[index] = true; }
      state.focusIndex = index;
      state.anchorIndex = index;
    } else {
      state.selection = {};
      state.selection[index] = true;
      state.focusIndex = index;
      state.anchorIndex = index;
    }
    updateRowClasses();
  }

  function moveFocus(newIndex, e) {
    if (state.view.length === 0) { return; }
    newIndex = Math.max(0, Math.min(state.view.length - 1, newIndex));
    if (e.shiftKey) {
      var anchor = state.anchorIndex >= 0 ? state.anchorIndex : (state.focusIndex >= 0 ? state.focusIndex : newIndex);
      state.anchorIndex = anchor;
      state.selection = {};
      var from = Math.min(anchor, newIndex), to = Math.max(anchor, newIndex);
      for (var i = from; i <= to; i++) { state.selection[i] = true; }
    } else if (!e.ctrlKey) {
      state.selection = {};
      state.selection[newIndex] = true;
      state.anchorIndex = newIndex;
    }
    state.focusIndex = newIndex;
    updateRowClasses();
    scrollToFocus();
  }

  function visibleRowCount() {
    var pane = $('listPane');
    if (state.viewMode === 'thumbs') {
      var first = $('listBody').children[0];
      var tileHeight = first ? Math.max(1, first.offsetHeight) : state.thumbSize;
      return Math.max(1, Math.floor(pane.clientHeight / tileHeight)) * thumbColumnCount();
    }
    var rowHeight = 24;
    return Math.max(1, Math.floor((pane.clientHeight - 24) / rowHeight) - 1);
  }

  function typeAheadSelect(ch) {
    clearTimeout(state.typeAheadTimer);
    state.typeAhead += ch.toLowerCase();
    state.typeAheadTimer = setTimeout(function () { state.typeAhead = ''; }, 800);
    var start = state.typeAhead.length === 1 ? state.focusIndex + 1 : Math.max(0, state.focusIndex);
    for (var n = 0; n < state.view.length; n++) {
      var i = (start + n) % state.view.length;
      if (state.view[i].name.toLowerCase().indexOf(state.typeAhead) === 0) {
        moveFocus(i, {});
        return;
      }
    }
  }

  // ------------------------------------------------------------------ rubber band selection

  function startRubberBand(e) {
    var pane = $('listPane');
    var rect = pane.getBoundingClientRect();
    var startX = e.clientX - rect.left + pane.scrollLeft;
    var startY = e.clientY - rect.top + pane.scrollTop;
    var additive = e.ctrlKey || e.shiftKey;
    var baseSelection = additive ? Object.assign({}, state.selection) : {};
    var box = null;

    function onMove(ev) {
      var x = ev.clientX - rect.left + pane.scrollLeft;
      var y = ev.clientY - rect.top + pane.scrollTop;
      if (!box) {
        if (Math.abs(x - startX) < 4 && Math.abs(y - startY) < 4) { return; }
        box = el('div', 'selection-rect');
        pane.appendChild(box);
      }
      var left = Math.min(x, startX), top = Math.min(y, startY);
      var width = Math.abs(x - startX), height = Math.abs(y - startY);
      box.style.left = left + 'px'; box.style.top = top + 'px';
      box.style.width = width + 'px'; box.style.height = height + 'px';

      state.selection = Object.assign({}, baseSelection);
      var rows = $('listBody').children;
      for (var i = 0; i < rows.length; i++) {
        var rowTop = rows[i].offsetTop, rowBottom = rowTop + rows[i].offsetHeight;
        var rowLeft = rows[i].offsetLeft, rowRight = rowLeft + rows[i].offsetWidth;
        var hitsX = state.viewMode !== 'thumbs' || (rowRight > left && rowLeft < left + width);
        if (hitsX && rowBottom > top && rowTop < top + height) { state.selection[i] = true; state.focusIndex = i; }
      }
      updateRowClasses();
    }

    function onUp() {
      document.removeEventListener('mousemove', onMove);
      document.removeEventListener('mouseup', onUp);
      if (box) { box.remove(); }
    }

    document.addEventListener('mousemove', onMove);
    document.addEventListener('mouseup', onUp);
  }

  // ------------------------------------------------------------------ tree

  var treeNodes = {}; // lower-case path -> { path, element, childrenElement, loaded }

  function createTreeNode(entry, depth) {
    var node = el('div', 'tree-node');
    var row = el('div', 'tree-row');
    row.style.paddingLeft = (4 + depth * 14) + 'px';
    var toggle = el('span', 'tree-toggle', '\u25B6');
    row.appendChild(toggle);
    row.appendChild(createIcon(entry));
    var label = el('span', 'tree-label', entry.name || (state.hostInfo ? state.hostInfo.hostDisplayName : 'Root'));
    row.appendChild(label);
    row.title = entry.path;
    var children = el('div', 'tree-children hidden');
    node.appendChild(row);
    node.appendChild(children);

    var info = { path: entry.path, row: row, toggle: toggle, children: children, depth: depth, loaded: false };
    treeNodes[entry.path.toLowerCase()] = info;

    toggle.onclick = function (e) { e.stopPropagation(); toggleTreeNode(info); };
    row.onclick = function () { selectTreeRow(info); navigate(info.path); };
    row.ondblclick = function () { toggleTreeNode(info); };
    row.oncontextmenu = function (e) {
      e.preventDefault();
      selectTreeRow(info);
      showFolderContextMenu(info.path, e.clientX, e.clientY);
    };
    attachDropTarget(row, function () { return info.path; });
    return node;
  }

  function selectTreeRow(info) {
    document.querySelectorAll('.tree-row.selected').forEach(function (r) { r.classList.remove('selected'); });
    info.row.classList.add('selected');
    state.treeSelectedPath = info.path;
  }

  // while the sub directories are loading, a spinner is shown behind the folder (repeated clicks are reusing the pending request)
  function loadTreeChildren(info) {
    if (info.loading) { return info.loading; }
    var spinner = el('span', 'tree-spinner');
    spinner.title = 'Loading…';
    info.row.appendChild(spinner);
    info.loading = loadTreeChildrenCore(info).then(function () {
      info.loading = null;
      spinner.remove();
    });
    return info.loading;
  }

  function loadTreeChildrenCore(info) {
    return api.subDirs(info.path).then(function (dirs) {
      info.children.innerHTML = '';
      (dirs || []).forEach(function (d) {
        info.children.appendChild(createTreeNode(d, info.depth + 1));
      });
      info.loaded = true;
      info.toggle.textContent = (dirs && dirs.length) ? (state.expanded[info.path] ? '\u25BC' : '\u25B6') : '';
      (dirs || []).forEach(function (d) {
        if (state.expanded[d.path]) {
          var child = treeNodes[d.path.toLowerCase()];
          expandTreeNode(child);
        }
      });
    }).catch(function () {
      info.toggle.textContent = '';
    });
  }

  function expandTreeNode(info) {
    state.expanded[info.path] = true;
    info.children.classList.remove('hidden');
    info.toggle.textContent = '\u25BC';
    if (!info.loaded) { return loadTreeChildren(info); }
    return Promise.resolve();
  }

  function toggleTreeNode(info) {
    if (state.expanded[info.path] && !info.children.classList.contains('hidden')) {
      delete state.expanded[info.path];
      info.children.classList.add('hidden');
      if (info.toggle.textContent) { info.toggle.textContent = '\u25B6'; }
    } else {
      expandTreeNode(info);
    }
  }

  function refreshTreeNode(path) {
    var info = treeNodes[path.toLowerCase()];
    if (info && info.loaded) { loadTreeChildren(info); }
  }

  function revealInTree(path) {
    var segments = path === '/' ? [] : path.substring(1).split('/');
    var acc = '/';
    var chain = Promise.resolve();
    var paths = ['/'];
    segments.forEach(function (s) { acc = joinPath(acc, s); paths.push(acc); });
    paths.forEach(function (p, i) {
      chain = chain.then(function () {
        var info = treeNodes[p.toLowerCase()];
        if (!info) { return; }
        if (i === paths.length - 1) {
          selectTreeRow(info);
          info.row.scrollIntoView({ block: 'nearest' });
          return;
        }
        return expandTreeNode(info);
      });
    });
    return chain;
  }

  function buildTree() {
    treeNodes = {};
    var tree = $('tree');
    tree.innerHTML = '';
    var root = createTreeNode({ path: '/', name: '', isDirectory: true, isVirtual: true }, 0);
    tree.appendChild(root);
    return expandTreeNode(treeNodes['/']);
  }

  // ------------------------------------------------------------------ operations

  function openEntry(entry) {
    if (entry.isDirectory) {
      navigate(entry.path);
      return;
    }
    api.open(entry.path).then(function (result) {
      if (result && result.errors && result.errors.length) { showErrors(result.errors); return; }
      if (!result || result.action !== 'Handled') {
        downloadFile(entry.path, true);
      }
    }).catch(handleError);
  }

  // external pages (like the Microsoft login) cannot be used within a WebView (Desktop host)
  // -> the host opens them in the default browser of the OS
  function openExternalUrl(url) {
    if (state.hostInfo && state.hostInfo.supportsOpenExternalUrl) {
      api.openExternalUrl(url).then(function (result) {
        if (result && result.errors && result.errors.length) { window.open(url, '_blank', 'noopener'); }
      }).catch(function () { window.open(url, '_blank', 'noopener'); });
    } else {
      window.open(url, '_blank', 'noopener');
    }
  }

  function onExternalLinkClick(e) {
    var link = e.target && e.target.closest ? e.target.closest('a[href]') : null;
    if (!link || !/^https?:\/\//i.test(link.href) || link.origin === window.location.origin) { return; }
    e.preventDefault();
    e.stopPropagation();
    openExternalUrl(link.href);
  }

  function downloadFile(path, inline) {
    var url = 'content/download?path=' + encodeURIComponent(path) + (inline ? '&inline=1' : '');
    if (inline) {
      window.open(url, '_blank');
    } else {
      var a = document.createElement('a');
      a.href = url;
      a.download = nameOf(path);
      document.body.appendChild(a);
      a.click();
      a.remove();
    }
  }

  function downloadSelection() {
    selectedEntries().filter(function (e) { return !e.isDirectory; }).forEach(function (e, i) {
      setTimeout(function () { downloadFile(e.path, false); }, i * 300);
    });
  }

  function newFolder() {
    if (state.searchMode) { return; }
    var base = 'New folder', name = base, n = 2;
    var existing = state.entries.map(function (e) { return e.name.toLowerCase(); });
    while (existing.indexOf(name.toLowerCase()) >= 0) { name = base + ' (' + n++ + ')'; }
    api.mkdir(state.currentPath, name).then(function (result) {
      handleResult(result);
      if (result.succeededCount > 0) {
        refreshTreeNode(state.currentPath);
        reload(result.resultingPaths).then(function () { beginRename(); });
      }
    }).catch(handleError);
  }

  function beginRename() {
    var entries = selectedEntries();
    if (entries.length !== 1 || state.focusIndex < 0) { return; }
    var entry = state.view[state.focusIndex];
    if (!state.selection[state.focusIndex]) { return; }
    if (entry.isVirtual || entry.isMountPoint) { setStatus('Mounts and virtual folders cannot be renamed here.', true); return; }
    var row = $('listBody').children[state.focusIndex];
    var nameSpan = row.querySelector('.name');
    var input = document.createElement('input');
    input.className = 'inline-rename';
    input.value = entry.name;
    nameSpan.replaceWith(input);
    input.focus();
    var dot = entry.isDirectory ? -1 : entry.name.lastIndexOf('.');
    input.setSelectionRange(0, dot > 0 ? dot : entry.name.length);

    var done = false;
    function finish(apply) {
      if (done) { return; }
      done = true;
      var newName = input.value.trim();
      if (!apply || !newName || newName === entry.name) { renderList(); $('listPane').focus(); return; }
      api.rename(entry.path, newName).then(function (result) {
        handleResult(result);
        if (entry.isDirectory) { refreshTreeNode(parentPath(entry.path)); }
        return reload(result.resultingPaths);
      }).catch(handleError).then(function () { $('listPane').focus(); });
    }
    input.onkeydown = function (e) {
      e.stopPropagation();
      if (e.key === 'Enter') { finish(true); }
      if (e.key === 'Escape') { finish(false); }
    };
    input.onblur = function () { finish(true); };
    input.onmousedown = function (e) { e.stopPropagation(); };
    input.ondblclick = function (e) { e.stopPropagation(); };
  }

  function deleteSelection() {
    var paths = selectedPaths();
    if (!paths.length) { return; }
    var text = paths.length === 1 ? 'Delete "' + nameOf(paths[0]) + '"?' : 'Delete ' + paths.length + ' items?';
    confirmDialog('Delete', text, 'Delete', true).then(function (ok) {
      if (!ok) { return; }
      api.del(paths).then(function (result) {
        handleResult(result, result.succeededCount + ' item(s) deleted');
        refreshAll(null);
      }).catch(handleError);
    });
  }

  function clipboardSet(mode) {
    var paths = selectedPaths();
    if (!paths.length) { return; }
    state.clipboard = { mode: mode, paths: paths };
    renderList();
    setStatus(paths.length + ' item(s) ' + (mode === 'cut' ? 'cut' : 'copied'));
  }

  function clipboardPaste(targetDirectory) {
    if (!state.clipboard || state.searchMode && !targetDirectory) { return; }
    targetDirectory = targetDirectory || state.currentPath;
    var clip = state.clipboard;
    var operation = clip.mode === 'cut' ? api.move : api.copy;
    setStatus((clip.mode === 'cut' ? 'Moving' : 'Copying') + ' ' + clip.paths.length + ' item(s)...');
    operation(clip.paths, targetDirectory).then(function (result) {
      handleResult(result, result.succeededCount + ' item(s) ' + (clip.mode === 'cut' ? 'moved' : 'copied'));
      if (clip.mode === 'cut') {
        state.clipboard = null;
        clip.paths.forEach(function (p) { refreshTreeNode(parentPath(p)); });
      }
      refreshTreeNode(targetDirectory);
      return reload(targetDirectory === state.currentPath ? result.resultingPaths : null);
    }).catch(handleError);
  }

  function transfer(paths, targetDirectory, copy) {
    paths = paths.filter(function (p) {
      return !isSameOrBelow(targetDirectory, p) && parentPath(p).toLowerCase() !== targetDirectory.toLowerCase();
    });
    if (!paths.length) { return; }
    var operation = copy ? api.copy : api.move;
    setStatus((copy ? 'Copying ' : 'Moving ') + paths.length + ' item(s)...');
    operation(paths, targetDirectory).then(function (result) {
      handleResult(result, result.succeededCount + ' item(s) ' + (copy ? 'copied' : 'moved'));
      paths.forEach(function (p) { refreshTreeNode(parentPath(p)); });
      refreshTreeNode(targetDirectory);
      return reload(null);
    }).catch(handleError);
  }

  function copyPathsToTextClipboard() {
    var text = selectedPaths().join('\n') || state.currentPath;
    if (navigator.clipboard) {
      navigator.clipboard.writeText(text).then(function () { setStatus('Path copied'); }, handleError);
    }
  }

  // ------------------------------------------------------------------ uploads

  function uploadFiles(files, targetDirectory) {
    targetDirectory = targetDirectory || state.currentPath;
    var list = Array.prototype.slice.call(files);
    if (!list.length) { return; }
    var done = 0, errors = [], uploaded = [];

    var chain = Promise.resolve();
    list.forEach(function (file) {
      chain = chain.then(function () {
        setStatus('Uploading ' + (done + 1) + '/' + list.length + ': ' + file.name);
        return uploadOne(file, targetDirectory, false).then(function (r) {
          if (r.conflict) {
            return confirmDialog('File exists', '"' + file.name + '" already exists. Overwrite?', 'Overwrite', false).then(function (ok) {
              return ok ? uploadOne(file, targetDirectory, true) : { skipped: true };
            });
          }
          return r;
        }).then(function (r) {
          done++;
          if (r.error) { errors.push(file.name + ': ' + r.error); }
          if (r.path) { uploaded.push(r.path); }
        });
      });
    });

    chain.then(function () {
      if (errors.length) { showErrors(errors); } else { setStatus(uploaded.length + ' file(s) uploaded'); }
      if (targetDirectory === state.currentPath) { reload(uploaded); }
    });
  }

  function uploadOne(file, targetDirectory, overwrite) {
    var url = 'content/upload?directory=' + encodeURIComponent(targetDirectory) +
      '&name=' + encodeURIComponent(file.name) + (overwrite ? '&overwrite=1' : '');
    return fetch(url, {
      method: 'POST',
      headers: { 'Content-Type': file.type || 'application/octet-stream' },
      body: file
    }).then(function (response) {
      return response.json().catch(function () { return {}; }).then(function (json) {
        if (response.ok) { return { path: json.path }; }
        if (response.status === 409 && !overwrite && /already exists/i.test(json.error || '')) { return { conflict: true }; }
        return { error: json.error || ('HTTP ' + response.status) };
      });
    }).catch(function (err) { return { error: err.message }; });
  }

  // ------------------------------------------------------------------ drag and drop

  var dragPaths = null;
  var nativeDragOutStarted = false;

  function attachDropTarget(element, getPath) {
    element.addEventListener('dragover', function (e) {
      var target = getPath();
      var internal = dragPaths !== null;
      var external = !internal && e.dataTransfer.types && Array.prototype.indexOf.call(e.dataTransfer.types, 'Files') >= 0;
      if (!internal && !external) { return; }
      if (internal && dragPaths.some(function (p) { return isSameOrBelow(target, p); })) { return; }
      e.preventDefault();
      e.stopPropagation();
      e.dataTransfer.dropEffect = internal ? (e.ctrlKey ? 'copy' : 'move') : 'copy';
      element.classList.add('drop-target');
    });
    element.addEventListener('dragleave', function () { element.classList.remove('drop-target'); });
    element.addEventListener('drop', function (e) {
      element.classList.remove('drop-target');
      $('dropOverlay').classList.add('hidden');
      var target = getPath();
      e.preventDefault();
      e.stopPropagation();
      if (dragPaths) {
        transfer(dragPaths, target, e.ctrlKey);
      } else if (e.dataTransfer.files && e.dataTransfer.files.length) {
        uploadFiles(e.dataTransfer.files, target);
      }
    });
  }

  function initListDragAndDrop() {
    var pane = $('listPane');

    pane.addEventListener('dragstart', function (e) {
      var index = rowIndexFromEvent(e);
      if (index < 0) { e.preventDefault(); return; }
      if (!state.selection[index]) {
        state.selection = {};
        state.selection[index] = true;
        state.focusIndex = index;
        updateRowClasses();
      }
      dragPaths = selectedPaths();
      nativeDragOutStarted = false;
      e.dataTransfer.effectAllowed = 'copyMove';
      e.dataTransfer.setData('text/plain', dragPaths.join('\n'));
      // Chromium/WebView2: allows dragging a single file out of the browser (onto the desktop)
      var files = selectedEntries().filter(function (x) { return !x.isDirectory; });
      if (files.length === 1) {
        var url = new URL('content/download?path=' + encodeURIComponent(files[0].path), location.href).href;
        e.dataTransfer.setData('DownloadURL', (files[0].mimeType || 'application/octet-stream') + ':' + files[0].name + ':' + url);
      }
    });

    pane.addEventListener('dragend', function () {
      dragPaths = null;
    });

    // native drag-out (desktop host): when the drag leaves the window, hand it over to the OS
    document.addEventListener('dragleave', function (e) {
      if (!dragPaths || nativeDragOutStarted || !state.hostInfo || !state.hostInfo.supportsNativeDragOut) { return; }
      var outside = e.clientX <= 0 || e.clientY <= 0 || e.clientX >= window.innerWidth || e.clientY >= window.innerHeight;
      if (outside) {
        nativeDragOutStarted = true;
        api.dragOut(dragPaths).catch(handleError);
      }
    });

    // external files dragged over the list -> overlay
    pane.addEventListener('dragover', function (e) {
      if (dragPaths || state.searchMode) { return; }
      if (e.dataTransfer.types && Array.prototype.indexOf.call(e.dataTransfer.types, 'Files') >= 0) {
        e.preventDefault();
        e.dataTransfer.dropEffect = 'copy';
        $('dropOverlay').classList.remove('hidden');
      }
    });
    pane.addEventListener('dragleave', function (e) {
      if (!pane.contains(e.relatedTarget)) { $('dropOverlay').classList.add('hidden'); }
    });
    pane.addEventListener('drop', function (e) {
      $('dropOverlay').classList.add('hidden');
      if (state.searchMode) { return; }
      e.preventDefault();
      if (dragPaths) {
        transfer(dragPaths, state.currentPath, e.ctrlKey);
      } else if (e.dataTransfer.files && e.dataTransfer.files.length) {
        uploadFiles(e.dataTransfer.files, state.currentPath);
      }
    });
  }

  // ------------------------------------------------------------------ context menu

  var menuKeyHandler = null;

  function showMenu(items, x, y) {
    var menu = $('contextMenu');
    menu.innerHTML = '';
    var lastWasSeparator = true;
    items.forEach(function (item) {
      if (item === '-') {
        if (!lastWasSeparator) { menu.appendChild(el('div', 'menu-separator')); lastWasSeparator = true; }
        return;
      }
      var div = el('div', 'menu-item' + (item.disabled ? ' disabled' : '') + (item.isDefault ? ' default' : ''));
      div.appendChild(el('span', null, item.label));
      if (item.shortcut) { div.appendChild(el('span', 'shortcut', item.shortcut)); }
      div.onclick = function () { hideMenu(); item.action(); };
      menu.appendChild(div);
      lastWasSeparator = false;
    });
    if (menu.lastChild && menu.lastChild.className === 'menu-separator') { menu.lastChild.remove(); }
    menu.classList.remove('hidden');
    var w = menu.offsetWidth, h = menu.offsetHeight;
    menu.style.left = Math.min(x, window.innerWidth - w - 4) + 'px';
    menu.style.top = Math.min(y, window.innerHeight - h - 4) + 'px';

    var active = -1;
    menuKeyHandler = function (e) {
      var entries = Array.prototype.slice.call(menu.querySelectorAll('.menu-item:not(.disabled)'));
      if (e.key === 'Escape') { hideMenu(); }
      else if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
        active = (active + (e.key === 'ArrowDown' ? 1 : entries.length - 1)) % entries.length;
        entries.forEach(function (en, i) { en.classList.toggle('active', i === active); });
      } else if (e.key === 'Enter' && active >= 0) { entries[active].click(); }
      else { return; }
      e.preventDefault();
      e.stopPropagation();
    };
    document.addEventListener('keydown', menuKeyHandler, true);
  }

  function hideMenu() {
    $('contextMenu').classList.add('hidden');
    if (menuKeyHandler) { document.removeEventListener('keydown', menuKeyHandler, true); menuKeyHandler = null; }
  }

  function appendHostMenuItems(items, paths, x, y) {
    if (!state.hostInfo || !state.hostInfo.supportsNativeContextMenu || !paths.length) {
      showMenu(items, x, y);
      return;
    }
    api.menuItems(paths).then(function (hostItems) {
      if (hostItems && hostItems.length) {
        items.push('-');
        var group = null;
        hostItems.forEach(function (hi) {
          if (group !== null && hi.group !== group) { items.push('-'); }
          group = hi.group;
          items.push({
            label: hi.label,
            isDefault: hi.isDefault,
            action: function () {
              api.exec(hi.commandId, paths).then(function (r) { handleResult(r); refreshAll(null); }).catch(handleError);
            }
          });
        });
      }
      showMenu(items, x, y);
    }).catch(function () { showMenu(items, x, y); });
  }

  function showItemContextMenu(x, y) {
    var entries = selectedEntries();
    var paths = selectedPaths();
    var single = entries.length === 1 ? entries[0] : null;
    var anyReadOnly = entries.some(function (e) { return e.isReadOnly || e.isVirtual || e.isMountPoint; });
    var anyFile = entries.some(function (e) { return !e.isDirectory; });
    var host = state.hostInfo || {};

    var items = [
      { label: 'Open', shortcut: 'Enter', isDefault: true, disabled: !single, action: function () { openEntry(single); } }
    ];
    if (single && single.isDirectory) {
      items.push({ label: 'Expand in tree', action: function () { revealInTree(single.path).then(function () { var n = treeNodes[single.path.toLowerCase()]; if (n) { expandTreeNode(n); } }); } });
    }
    if (single && !single.isDirectory) {
      items.push({ label: 'Open in browser tab', action: function () { downloadFile(single.path, true); } });
    }
    if (state.searchMode && single) {
      items.push({ label: 'Open containing folder', action: function () { var p = single.path; navigate(parentPath(p)).then(function () { selectPaths([p]); }); } });
    }
    items.push({ label: 'Download', disabled: !anyFile, action: downloadSelection });
    if (host.supportsRevealInOsExplorer) {
      items.push({ label: 'Show in OS explorer', disabled: !single, action: function () { api.reveal(single.path).then(handleResult).catch(handleError); } });
    }
    items.push('-');
    items.push({ label: 'Cut', shortcut: 'Ctrl+X', disabled: anyReadOnly, action: function () { clipboardSet('cut'); } });
    items.push({ label: 'Copy', shortcut: 'Ctrl+C', action: function () { clipboardSet('copy'); } });
    if (single && single.isDirectory) {
      items.push({ label: 'Paste into', shortcut: '', disabled: !state.clipboard || single.isVirtual, action: function () { clipboardPaste(single.path); } });
    }
    if (host.supportsClipboardFiles) {
      items.push({ label: 'Copy to OS clipboard', action: function () { api.osClipboard(paths).then(function (r) { handleResult(r, 'Copied to clipboard'); }).catch(handleError); } });
    }
    items.push({ label: 'Copy path', shortcut: 'Ctrl+Shift+C', action: copyPathsToTextClipboard });
    items.push('-');
    items.push({ label: 'Rename', shortcut: 'F2', disabled: !single || anyReadOnly, action: beginRename });
    items.push({ label: 'Delete', shortcut: 'Del', disabled: anyReadOnly, action: deleteSelection });

    appendHostMenuItems(items, paths, x, y);
  }

  function showFolderContextMenu(folderPath, x, y) {
    var isCurrent = folderPath === state.currentPath;
    var items = [];
    if (!isCurrent) {
      items.push({ label: 'Open', isDefault: true, action: function () { navigate(folderPath); } });
    }
    if (isCurrent) {
      items.push({ label: 'Refresh', shortcut: 'F5', action: function () { refreshAll(null); } });
      items.push({ label: 'New folder', shortcut: 'Ctrl+Shift+N', disabled: state.searchMode, action: newFolder });
      items.push({ label: 'Upload files...', shortcut: 'Ctrl+U', disabled: state.searchMode, action: function () { $('uploadInput').click(); } });
      items.push('-');
      items.push({ label: 'Select all', shortcut: 'Ctrl+A', action: selectAll });
    }
    items.push({ label: 'Paste', shortcut: isCurrent ? 'Ctrl+V' : '', disabled: !state.clipboard, action: function () { clipboardPaste(folderPath); } });
    items.push({ label: 'Copy path', action: function () { if (navigator.clipboard) { navigator.clipboard.writeText(folderPath); } } });
    if (state.hostInfo && state.hostInfo.supportsRevealInOsExplorer) {
      items.push({ label: 'Show in OS explorer', action: function () { api.reveal(folderPath).then(handleResult).catch(handleError); } });
    }
    if (state.hostInfo && state.hostInfo.canConfigureMounts) {
      items.push('-');
      items.push({ label: 'Configure mounts...', action: showMountsDialog });
    }
    showMenu(items, x, y);
  }

  function selectAll() {
    state.selection = {};
    for (var i = 0; i < state.view.length; i++) { state.selection[i] = true; }
    updateRowClasses();
  }

  // ------------------------------------------------------------------ dialogs

  function openDialog(title, bodyElement, buttons) {
    return new Promise(function (resolve) {
      $('dialogTitle').textContent = title;
      var body = $('dialogBody');
      body.innerHTML = '';
      body.appendChild(bodyElement);
      var buttonHost = $('dialogButtons');
      buttonHost.innerHTML = '';
      var close = function (value) {
        $('dialogHost').classList.add('hidden');
        document.removeEventListener('keydown', keyHandler, true);
        resolve(value);
        $('listPane').focus();
      };
      buttons.forEach(function (b) {
        var btn = el('button', b.className || '', b.label);
        btn.onclick = function () {
          if (b.validate && !b.validate()) { return; }
          close(b.value);
        };
        buttonHost.appendChild(btn);
      });
      var keyHandler = function (e) {
        if (e.key === 'Escape') { e.preventDefault(); e.stopPropagation(); close(false); }
        else if (e.key === 'Enter' && e.target.tagName !== 'TEXTAREA' && e.target.tagName !== 'SELECT') {
          e.preventDefault(); e.stopPropagation();
          var primary = buttonHost.querySelector('.primary, .danger');
          if (primary) { primary.click(); }
        }
        e.stopPropagation();
      };
      document.addEventListener('keydown', keyHandler, true);
      $('dialogHost').classList.remove('hidden');
      var firstInput = body.querySelector('input, select');
      var primaryButton = buttonHost.querySelector('.primary, .danger');
      if (firstInput) { firstInput.focus(); } else if (primaryButton) { primaryButton.focus(); }
    });
  }

  function confirmDialog(title, text, okLabel, dangerous) {
    return openDialog(title, el('div', null, text), [
      { label: 'Cancel', value: false },
      { label: okLabel, value: true, className: dangerous ? 'danger' : 'primary' }
    ]);
  }

  function showErrors(errors) {
    setStatus(errors.length + ' error(s): ' + errors[0], true);
    var list = el('ul', 'error-list');
    errors.forEach(function (e) { list.appendChild(el('li', null, e)); });
    openDialog('Some operations failed', list, [{ label: 'OK', value: true, className: 'primary' }]);
  }

  // edits the given (mutable) array of mount points in place
  function buildMountEditor(providerTypes, mountPoints) {
      var container = el('div');
      var table = el('table', 'mounts');
      container.appendChild(table);
      var addButton = el('button', null, '+ Add mount');
      container.appendChild(addButton);

      function providerOf(type) {
        return providerTypes.filter(function (p) { return p.providerType === type; })[0];
      }

      function render() {
        table.innerHTML = '<tr><th>Mount path</th><th>Provider</th><th>Settings</th><th>Read-only</th><th title="Wraps the mount into a cache (metadata in memory, contents on disk) - otherwise real-time access">Cache</th><th></th></tr>';
        mountPoints.forEach(function (mp, index) {
          var tr = document.createElement('tr');

          var pathCell = el('td');
          var pathInput = el('input');
          pathInput.value = mp.mountPath || '';
          pathInput.placeholder = '/Name';
          pathInput.oninput = function () { mp.mountPath = pathInput.value; };
          pathCell.appendChild(pathInput);
          tr.appendChild(pathCell);

          var providerCell = el('td');
          var select = el('select');
          providerTypes.forEach(function (p) {
            var option = el('option', null, p.displayName);
            option.value = p.providerType;
            option.title = p.description || '';
            select.appendChild(option);
          });
          select.value = mp.providerType;
          select.onchange = function () { mp.providerType = select.value; render(); };
          providerCell.appendChild(select);
          tr.appendChild(providerCell);

          var settingsCell = el('td');
          var grid = el('div', 'mount-settings');
          var provider = providerOf(mp.providerType);
          ((provider && provider.settingNames) || []).forEach(function (settingName) {
            var descriptor = ((provider && provider.settings) || []).filter(function (s) { return s.name === settingName; })[0] || {};
            var label = el('label', null, settingName);
            label.title = descriptor.description || '';
            grid.appendChild(label);
            var current = mp.settings[settingName] || '';
            var input;
            if (descriptor.options && descriptor.options.length) {
              // technical values (like connection ids) are chosen via their display labels
              input = el('select');
              var options = descriptor.options.slice();
              if (current && !options.some(function (o) { return o.value === current; })) {
                options.push({ value: current, label: current + ' (unknown)' });
              }
              if (!current) {
                var empty = el('option', null, '(please choose)');
                empty.value = '';
                input.appendChild(empty);
              }
              options.forEach(function (o) {
                var option = el('option', null, o.label || o.value);
                option.value = o.value;
                input.appendChild(option);
              });
              input.value = current;
              input.onchange = function () { mp.settings[settingName] = input.value; };
            } else {
              input = el('input');
              input.value = current;
              input.placeholder = descriptor.placeholder || '';
              input.oninput = function () { mp.settings[settingName] = input.value; };
            }
            input.title = descriptor.description || '';
            grid.appendChild(input);
          });
          settingsCell.appendChild(grid);
          tr.appendChild(settingsCell);

          var roCell = el('td', 'ro');
          var ro = el('input');
          ro.type = 'checkbox';
          ro.checked = mp.isReadOnly;
          ro.onchange = function () { mp.isReadOnly = ro.checked; };
          roCell.appendChild(ro);
          tr.appendChild(roCell);

          var cacheCell = el('td', 'ro');
          var cache = el('input');
          cache.type = 'checkbox';
          cache.checked = !!mp.enableCaching;
          cache.title = 'Enable caching for this mount';
          cache.onchange = function () { mp.enableCaching = cache.checked; };
          cacheCell.appendChild(cache);
          tr.appendChild(cacheCell);

          var removeCell = el('td');
          var remove = el('button', 'danger', '\u2715');
          remove.title = 'Remove mount';
          remove.onclick = function () { mountPoints.splice(index, 1); render(); };
          removeCell.appendChild(remove);
          tr.appendChild(removeCell);

          table.appendChild(tr);
        });
      }

      // for example after a OneDrive connection was added (new options for the 'ConnectionId' combobox)
      container.setProviderTypes = function (newProviderTypes) {
        providerTypes = newProviderTypes || [];
        render();
      };

      addButton.onclick = function () {
        mountPoints.push({ mountPath: '/', providerType: providerTypes.length ? providerTypes[0].providerType : '', isReadOnly: false, enableCaching: false, settings: {} });
        render();
      };

      render();

      return container;
  }


  // ------------------------------------------------------------------ mounts & administration (one dialog with tabs)

  // UJMW client for the administration methods: either this host ('api/repository', shares its route with
  // the IAfsRepository) or a 'ujmw' mount of the current profile (forwarded by this host incl. its authorization header)
  function adminClient(mountPath) {
    return function (method, args) {
      var url = 'api/repository/' + method;
      if (mountPath) {
        url = 'mount-admin/' + method + '?mountPath=' + encodeURIComponent(mountPath);
      }
      return fetch(url, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify(args || {})
      }).then(function (response) {
        return response.text().then(function (t) {
          if (!response.ok) { throw new Error('HTTP ' + response.status + (t ? ': ' + t : '')); }
          var wrapper = t ? JSON.parse(t) : {};
          var fault = wrapper.fault !== undefined ? wrapper.fault : wrapper.Fault;
          if (fault) { throw new Error(fault); }
          var ret = wrapper['return'] !== undefined ? wrapper['return'] : wrapper.Return;
          return normalizeKeys(ret, false);
        });
      });
    };
  }

  // resolves with { name } if the administration is accessible, otherwise with { error } (never rejects)
  function probeAdministration(admin) {
    return admin('GetBackendDisplayName', {}).then(function (name) {
      return { name: name || '?', error: null };
    }).catch(function (err) {
      return { name: null, error: describeProbeError(err) };
    });
  }

  // translates the typical failures into a hint for the user
  function describeProbeError(err) {
    var message = (err && err.message) || String(err);
    var hint = '';
    if (message.indexOf('HTTP 401') === 0) {
      hint = 'token missing/invalid (check the AuthorizationHeader "Bearer <jwt>" and the JwtValidationKey of the remote host)';
    } else if (message.indexOf('HTTP 403') === 0) {
      hint = 'token valid, but the required scope (e.g. API:AfsAdministration) is missing';
    } else if (message.indexOf('HTTP 404') === 0) {
      hint = 'administration not published by the remote host (disabled or no token validation configured) or the Url does not point to ".../api/repository"';
    } else if (message.indexOf('HTTP 502') === 0 || message.indexOf('HTTP 504') === 0) {
      hint = 'remote host not reachable';
    }
    if (message.length > 300) { message = message.substring(0, 300) + '\u2026'; }
    return hint ? message + ' \u2192 ' + hint : message;
  }

  function labeledInput(grid, label, value, placeholder, type) {
    grid.appendChild(el('label', null, label));
    var input = el('input');
    if (type) { input.type = type; }
    input.value = value || '';
    input.placeholder = placeholder || '';
    grid.appendChild(input);
    return input;
  }

  function copyMountPoints(source) {
    return (source || []).map(function (m) {
      return { mountPath: m.mountPath, providerType: m.providerType, isReadOnly: !!m.isReadOnly, enableCaching: !!m.enableCaching, settings: Object.assign({}, m.settings || {}) };
    });
  }

  function showMountsDialog() {
    var cleanups = [];
    var container = el('div', 'admin');
    var tabBar = el('div', 'tab-bar');
    container.appendChild(tabBar);
    var statusLine = el('div', 'admin-status');
    container.appendChild(statusLine);
    var pageHost = el('div', 'tab-pages');
    container.appendChild(pageHost);

    function addTab(title) {
      var button = el('button', 'tab', title);
      var page = el('div', 'tab-page hidden');
      button.onclick = function () {
        tabBar.querySelectorAll('.tab').forEach(function (b) { b.classList.remove('active'); });
        pageHost.querySelectorAll('.tab-page').forEach(function (p) { p.classList.add('hidden'); });
        button.classList.add('active');
        page.classList.remove('hidden');
      };
      tabBar.appendChild(button);
      pageHost.appendChild(page);
      return { button: button, page: page };
    }

    Promise.all([api.providerTypes(), api.mountPoints()]).then(function (results) {
      var providerTypes = results[0] || [];
      var currentMounts = results[1] || [];

      // first tab: always the mounts of the current profile on this host
      var localTab = addTab('Mounts');
      localTab.button.click();
      var localMountEditor = renderCurrentProfileMounts(localTab.page, providerTypes, currentMounts);

      // transparent outcome of the administration probes (local host and every 'ujmw' mount)
      var probeSection = el('div', 'admin-section');
      probeSection.appendChild(el('h4', null, 'Administration access'));
      var probeList = el('div', 'admin-probes');
      probeSection.appendChild(probeList);
      localTab.page.appendChild(probeSection);

      function addProbeLine(label) {
        var line = el('div', 'admin-probe', label + ': checking\u2026');
        probeList.appendChild(line);
        return function (result) {
          if (result.error) {
            line.className = 'admin-probe error-list';
            line.textContent = label + ': no access \u2013 ' + result.error;
          } else {
            line.className = 'admin-probe admin-ok';
            line.textContent = label + ': OK (' + result.name + ')';
          }
        };
      }

      if (state.hostInfo && state.hostInfo.isBackendAdministrationAvailable) {
        var localAdmin = adminClient(null);
        var reportLocal = addProbeLine('This host');
        probeAdministration(localAdmin).then(function (result) {
          reportLocal(result);
          if (result.name) {
            var localOneDriveTab = addTab('OneDrive connections');
            var localRemoteTab = addTab('FTP / SFTP connections');
            var localGitTab = addTab('Git connections');
            renderProviderSetup(localOneDriveTab.page, localRemoteTab.page, localGitTab.page, localAdmin, statusLine, cleanups, function () {
              api.providerTypes().then(localMountEditor.setProviderTypes).catch(function () { });
            });
          }
        });
      } else {
        probeList.appendChild(el('div', 'admin-probe admin-hint', 'This host: administration not available'));
      }

      var ujmwMounts = currentMounts.filter(function (m) { return (m.providerType || '').toLowerCase() === 'ujmw'; });
      if (ujmwMounts.length === 0) {
        probeList.appendChild(el('div', 'admin-probe admin-hint', 'No \'ujmw\' mounts configured'));
      }

      // one additional tab for each 'ujmw' mount, which grants administrative access
      ujmwMounts.forEach(function (m) {
        var remoteAdmin = adminClient(m.mountPath);
        var url = (m.settings && m.settings.Url) || '';
        var reportRemote = addProbeLine(m.mountPath + ' (' + url + ')');
        probeAdministration(remoteAdmin).then(function (result) {
          reportRemote(result);
          if (!result.name) { return; }
          var tab = addTab('Mounts (@' + result.name + ')');
          tab.button.title = m.mountPath + ' \u2192 ' + url;
          var remoteMounts = renderProfileMounts(tab.page, remoteAdmin, statusLine);
          var remoteOneDriveTab = addTab('OneDrive connections (@' + result.name + ')');
          var remoteRemoteTab = addTab('FTP / SFTP connections (@' + result.name + ')');
          var remoteGitTab = addTab('Git connections (@' + result.name + ')');
          remoteOneDriveTab.button.title = tab.button.title;
          remoteRemoteTab.button.title = tab.button.title;
          remoteGitTab.button.title = tab.button.title;
          renderProviderSetup(remoteOneDriveTab.page, remoteRemoteTab.page, remoteGitTab.page, remoteAdmin, statusLine, cleanups, remoteMounts.reloadProviderTypes);
        });
      });
    }).catch(function (err) { statusLine.textContent = 'Error: ' + err.message; });

    openDialog('Mounts', container, [
      { label: 'Close', value: true, className: 'primary' }
    ]).then(function () { cleanups.forEach(function (c) { c(); }); });
  }

  function renderCurrentProfileMounts(host, providerTypes, currentMounts) {
    var section = el('div', 'admin-section');
    section.appendChild(el('h4', null, 'Mounts (profile: ' + (state.hostInfo ? state.hostInfo.profileId : '') + ')'));
    var mountPoints = copyMountPoints(currentMounts);
    var editor = buildMountEditor(providerTypes, mountPoints);
    section.appendChild(editor);
    var errorLine = el('div', 'error-list');
    var save = el('button', 'primary', 'Save mounts');
    var saving = false;
    save.onclick = function () {
      if (saving) { return; }
      saving = true;
      errorLine.textContent = '';
      api.saveMountPoints(mountPoints).then(function (error) {
        saving = false;
        if (error) { errorLine.textContent = error; return; }
        setStatus('Mounts saved');
        buildTree().then(function () { navigate('/'); });
      }).catch(function (err) { saving = false; errorLine.textContent = err.message; });
    };
    section.appendChild(save);
    section.appendChild(errorLine);
    host.appendChild(section);
    return editor;
  }

  // mounts of any profile of an administrated backend
  function renderProfileMounts(host, admin, statusLine) {
    var section = el('div', 'admin-section');
    section.appendChild(el('h4', null, 'Mounts'));
    var row = el('div', 'admin-row');
    row.appendChild(el('span', null, 'Profile: '));
    var profileInput = el('input');
    profileInput.value = 'default';
    profileInput.style.width = '200px';
    row.appendChild(profileInput);
    var loadButton = el('button', null, 'Load');
    row.appendChild(loadButton);
    section.appendChild(row);
    var editorHost = el('div');
    section.appendChild(editorHost);
    var errorLine = el('div', 'error-list');
    section.appendChild(errorLine);
    host.appendChild(section);

    var editor = null;

    loadButton.onclick = function () {
      errorLine.textContent = '';
      editorHost.innerHTML = '';
      editor = null;
      var profileId = profileInput.value;
      Promise.all([admin('GetProviderTypes', {}), admin('GetMountPoints', { profileId: profileId })]).then(function (results) {
        var mountPoints = copyMountPoints(results[1]);
        editor = buildMountEditor(results[0] || [], mountPoints);
        editorHost.appendChild(editor);
        var save = el('button', 'primary', 'Save mounts of "' + profileId + '"');
        save.onclick = function () {
          errorLine.textContent = '';
          admin('SaveMountPoints', { profileId: profileId, mountPoints: mountPoints }).then(function (error) {
            if (error) { errorLine.textContent = error; return; }
            statusLine.textContent = 'Mounts of profile "' + profileId + '" saved';
          }).catch(function (err) { errorLine.textContent = err.message; });
        };
        editorHost.appendChild(save);
      }).catch(function (err) { errorLine.textContent = err.message; });
    };
    loadButton.click();

    return {
      reloadProviderTypes: function () {
        admin('GetProviderTypes', {}).then(function (providerTypes) {
          if (editor) { editor.setProviderTypes(providerTypes); }
        }).catch(function () { });
      }
    };
  }

  // provider setup (currently: OneDrive connections) of an administrated backend
  var oneDriveHowToUrl = 'https://github.com/KornSW/AbstractFileSystem/blob/master/doc/onedrive-setup-walkthrough.md#part-1-entra-id-app-registration-every-click';
  var oneDriveDefaultScopes = 'Files.ReadWrite.All User.Read offline_access';

  function renderProviderSetup(host, remoteConnectionHost, gitConnectionHost, admin, statusLine, cleanups, onConnectionsChanged) {
    function connectionsChanged() {
      refresh();
      if (onConnectionsChanged) { onConnectionsChanged(); }
    }
    var pollTimer = null;
    function stopPolling() { if (pollTimer) { clearTimeout(pollTimer); pollTimer = null; } }
    cleanups.push(stopPolling);

    var section = el('div', 'admin-section');
    section.appendChild(el('h4', null, 'OneDrive connections'));
    var table = el('table', 'mounts');
    section.appendChild(table);
    var addButton = el('button', null, '+ Add connection');
    section.appendChild(addButton);
    var loginBox = el('div', 'admin-login hidden');
    section.appendChild(loginBox);
    var errorLine = el('div', 'error-list');
    section.appendChild(errorLine);
    host.appendChild(section);

    function refresh() {
      admin('GetOneDriveConnections', {}).then(function (connections) {
        table.innerHTML = '<tr><th>Connection</th><th>Mode</th><th>Tenant / Client</th><th>Status</th><th></th></tr>';
        (connections || []).forEach(function (c) {
          var tr = document.createElement('tr');
          var nameCell = el('td', null, c.displayName || c.connectionId);
          nameCell.title = 'Id: ' + c.connectionId;
          tr.appendChild(nameCell);
          tr.appendChild(el('td', null, c.authMode));
          tr.appendChild(el('td', null, c.tenantId + ' / ' + c.clientId));
          var statusCell = el('td', null, c.status + (c.statusMessage ? ': ' + c.statusMessage : ''));
          statusCell.className = 'status-' + (c.status || '').toLowerCase();
          tr.appendChild(statusCell);
          var actions = el('td', 'admin-actions');
          var edit = el('button', null, 'Edit');
          edit.onclick = function () { editConnection(c); };
          actions.appendChild(edit);
          if (c.authMode !== 'AppOnly') {
            var login = el('button', 'primary', 'Login\u2026');
            login.onclick = function () { startLogin(c.connectionId); };
            actions.appendChild(login);
          }
          var test = el('button', null, 'Test');
          test.onclick = function () {
            errorLine.textContent = 'Testing\u2026';
            var selector = c.authMode === 'AppOnly' ? prompt('Drive selector for app-only access (e.g. users/{upn}/drive or sites/{id}/drive):', '') : 'me/drive';
            if (selector === null) { errorLine.textContent = ''; return; }
            admin('TestOneDriveConnection', { connectionId: c.connectionId, driveSelector: selector }).then(function (d) {
              errorLine.textContent = '';
              statusLine.textContent = 'Test OK: ' + d;
            }).catch(function (err) { errorLine.textContent = err.message; refresh(); });
          };
          actions.appendChild(test);
          var signOut = el('button', null, 'Sign out');
          signOut.onclick = function () { admin('SignOutOneDriveConnection', { connectionId: c.connectionId }).then(refresh).catch(function (err) { errorLine.textContent = err.message; }); };
          if (c.authMode !== 'AppOnly') { actions.appendChild(signOut); }
          var del = el('button', 'danger', '\u2715');
          del.title = 'Delete connection';
          del.onclick = function () {
            if (!confirm('Delete the connection "' + (c.displayName || c.connectionId) + '" including its tokens?')) { return; }
            admin('DeleteOneDriveConnection', { connectionId: c.connectionId }).then(function (error) {
              if (error) { errorLine.textContent = error; }
              connectionsChanged();
            }).catch(function (err) { errorLine.textContent = err.message; });
          };
          actions.appendChild(del);
          tr.appendChild(actions);
          table.appendChild(tr);
        });
      }).catch(function (err) { errorLine.textContent = err.message; });
    }

    var activeForm = null;

    function editConnection(existing) {
      // only one edit form at a time (a second click on 'Edit' / '+ Add connection' replaces it)
      if (activeForm) { activeForm.remove(); }
      var form = el('div', 'admin-form');
      activeForm = form;
      var grid = el('div', 'mount-settings');
      form.appendChild(grid);
      var c = existing || { connectionId: '', displayName: '', authMode: 'Delegated', tenantId: 'common', clientId: '', scopes: '' };
      // the connection id is technical (generated by the backend) - the user only sees the display name
      var nameInput = labeledInput(grid, 'Display name', c.displayName, 'e.g. My OneDrive');
      grid.appendChild(el('label', null, 'Client id'));
      var clientRow = el('div', 'input-with-info');
      var clientInput = el('input');
      clientInput.value = c.clientId || '';
      clientInput.placeholder = 'application (client) id of the Entra app registration (GUID)';
      clientRow.appendChild(clientInput);
      var howTo = el('a', 'info-link', 'ⓘ');
      howTo.href = oneDriveHowToUrl;
      howTo.target = '_blank';
      howTo.rel = 'noopener noreferrer';
      howTo.title = 'How to create the app registration (opens the walkthrough on GitHub)';
      clientRow.appendChild(howTo);
      grid.appendChild(clientRow);

      // everything else has suitable defaults -> collapsed
      var advanced = el('details', 'admin-advanced');
      advanced.appendChild(el('summary', null, 'Advanced settings'));
      var advancedGrid = el('div', 'mount-settings');
      advanced.appendChild(advancedGrid);
      form.appendChild(advanced);
      advancedGrid.appendChild(el('label', null, 'Auth mode'));
      var modeSelect = el('select');
      ['Delegated', 'AppOnly'].forEach(function (m) { var o = el('option', null, m); o.value = m; modeSelect.appendChild(o); });
      modeSelect.value = c.authMode || 'Delegated';
      advancedGrid.appendChild(modeSelect);
      var tenantInput = labeledInput(advancedGrid, 'Tenant id', c.tenantId, 'common / organizations / consumers / tenant GUID');
      var secretInput = labeledInput(advancedGrid, 'Client secret', '', existing && existing.hasClientSecret ? '(unchanged)' : 'only for AppOnly', 'password');
      var scopesInput = labeledInput(advancedGrid, 'Scopes', c.scopes || oneDriveDefaultScopes, oneDriveDefaultScopes);
      modeSelect.onchange = function () { if (modeSelect.value === 'AppOnly') { advanced.open = true; } };
      var formError = el('div', 'error-list');
      form.appendChild(formError);
      var saveButton = el('button', 'primary', 'Save connection');
      var cancelButton = el('button', null, 'Cancel');
      form.appendChild(saveButton);
      form.appendChild(cancelButton);
      cancelButton.onclick = function () { form.remove(); };
      saveButton.onclick = function () {
        formError.textContent = '';
        admin('SaveOneDriveConnection', {
          connection: {
            connectionId: c.connectionId, displayName: nameInput.value, authMode: modeSelect.value,
            tenantId: tenantInput.value, clientId: clientInput.value, clientSecret: secretInput.value, scopes: scopesInput.value
          }
        }).then(function (error) {
          if (error) { formError.textContent = error; return; }
          form.remove();
          connectionsChanged();
        }).catch(function (err) { formError.textContent = err.message; });
      };
      section.insertBefore(form, loginBox);
      nameInput.focus();
    }

    function startLogin(connectionId) {
      stopPolling();
      errorLine.textContent = '';
      loginBox.classList.remove('hidden');
      loginBox.textContent = 'Starting login\u2026';
      admin('BeginOneDriveDeviceLogin', { connectionId: connectionId }).then(function (s) {
        showLoginState(connectionId, s);
      }).catch(function (err) { loginBox.textContent = err.message; });
    }

    function showLoginState(connectionId, s) {
      loginBox.innerHTML = '';
      if (s.state === 'Pending') {
        loginBox.appendChild(el('div', null, 'Open the following page, sign in with the account whose OneDrive should be used by the backend and enter the code:'));
        var link = el('a', null, s.verificationUrl);
        link.href = s.verificationUrl;
        link.target = '_blank';
        link.rel = 'noopener noreferrer';
        loginBox.appendChild(link);
        var code = el('div', 'admin-code', s.userCode);
        code.title = 'Click to copy';
        code.onclick = function () { if (navigator.clipboard) { navigator.clipboard.writeText(s.userCode); } };
        loginBox.appendChild(code);
        loginBox.appendChild(el('div', 'admin-hint', 'Waiting for the login (expires ' + formatTime(s.expiresUtc) + ')\u2026'));
        pollTimer = setTimeout(function () {
          admin('PollOneDriveDeviceLogin', { connectionId: connectionId }).then(function (next) {
            showLoginState(connectionId, next);
          }).catch(function (err) { loginBox.textContent = err.message; });
        }, Math.max(2, s.intervalSeconds || 5) * 1000);
        return;
      }
      stopPolling();
      loginBox.appendChild(el('div', s.state === 'Succeeded' ? 'admin-ok' : 'error-list', s.state + ': ' + (s.message || '')));
      refresh();
    }

    addButton.onclick = function () { editConnection(null); };
    refresh();
    renderRemoteConnectionSetup(remoteConnectionHost, admin, statusLine, onConnectionsChanged, 'ftp');
    renderRemoteConnectionSetup(gitConnectionHost, admin, statusLine, onConnectionsChanged, 'git');
  }

  // provider setup: FTP/FTPS + SFTP connections (kind 'ftp') or Git connections (kind 'git'), both stored as remote connections
  // (optional - older backends without these methods hide the section)
  function renderRemoteConnectionSetup(host, admin, statusLine, onConnectionsChanged, kind) {
    var isGitKind = (kind === 'git');
    var kindTitle = isGitKind ? 'Git connections' : 'FTP / FTPS / SFTP connections';
    var section = el('div', 'admin-section');
    section.appendChild(el('h4', null, kindTitle));
    var table = el('table', 'mounts');
    section.appendChild(table);
    var addFtp = el('button', null, '+ Add FTP/FTPS connection');
    var addSftp = el('button', null, '+ Add SFTP connection');
    var addGit = el('button', null, '+ Add Git connection');
    addGit.title = 'Any Git server with HTTPS access (GitHub, Azure DevOps, GitLab, Gitea, ...) - no local clone';
    if (isGitKind) {
      section.appendChild(addGit);
    } else {
      section.appendChild(addFtp);
      section.appendChild(addSftp);
    }
    var errorLine = el('div', 'error-list');
    section.appendChild(errorLine);
    host.appendChild(section);

    function connectionsChanged() {
      refresh();
      if (onConnectionsChanged) { onConnectionsChanged(); }
    }

    function refresh() {
      admin('GetRemoteConnections', {}).then(function (connections) {
        if (isGitKind) {
          table.innerHTML = '<tr><th>Connection</th><th>Access</th><th>Repository</th><th>Authentication</th><th></th></tr>';
        } else {
          table.innerHTML = '<tr><th>Connection</th><th>Protocol</th><th>Server</th><th>User</th><th></th></tr>';
        }
        (connections || []).filter(function (c) {
          return (c.protocol === 'git') === isGitKind;
        }).forEach(function (c) {
          var tr = document.createElement('tr');
          var nameCell = el('td', null, c.displayName || c.connectionId);
          nameCell.title = 'Id: ' + c.connectionId;
          tr.appendChild(nameCell);
          var protocolText = c.protocol === 'sftp' ? 'SFTP' : (c.encryption === 'None' ? 'FTP (unencrypted)' : 'FTPS (' + c.encryption + ')');
          var serverText = c.host + (c.port ? ':' + c.port : '');
          var userText = c.userName || '(anonymous)';
          if (c.protocol === 'git') {
            protocolText = c.readOnly ? 'read-only' : 'read/write';
            serverText = c.repositoryUrl + (c.branch ? ' @ ' + c.branch : '');
            userText = c.authentication === 'Anonymous' ? '(anonymous)' : (c.authentication === 'Bearer' ? '(bearer token)' : (c.userName || '(token)'));
          }
          tr.appendChild(el('td', null, protocolText));
          tr.appendChild(el('td', null, serverText));
          tr.appendChild(el('td', null, userText));
          var actions = el('td', 'admin-actions');
          var edit = el('button', null, 'Edit');
          edit.onclick = function () { editConnection(c); };
          actions.appendChild(edit);
          var test = el('button', null, 'Test');
          test.onclick = function () {
            var rootPath = prompt('Directory to list for the test:', '/');
            if (rootPath === null) { return; }
            errorLine.textContent = 'Testing\u2026';
            admin('TestRemoteConnection', { connectionId: c.connectionId, rootPath: rootPath }).then(function (d) {
              errorLine.textContent = '';
              statusLine.textContent = 'Test OK: ' + d;
            }).catch(function (err) { errorLine.textContent = err.message; });
          };
          actions.appendChild(test);
          var del = el('button', 'danger', '\u2715');
          del.title = 'Delete connection';
          del.onclick = function () {
            if (!confirm('Delete the connection "' + (c.displayName || c.connectionId) + '" including its secrets?')) { return; }
            admin('DeleteRemoteConnection', { connectionId: c.connectionId }).then(function (error) {
              if (error) { errorLine.textContent = error; }
              connectionsChanged();
            }).catch(function (err) { errorLine.textContent = err.message; });
          };
          actions.appendChild(del);
          tr.appendChild(actions);
          table.appendChild(tr);
        });
      }).catch(function () {
        // the backend does not offer FTP/SFTP/Git connections (convention: optional feature)
        section.remove();
        host.appendChild(el('div', 'admin-hint', kindTitle + ' are not available on this backend.'));
      });
    }

    function selectInput(grid, label, values, value) {
      grid.appendChild(el('label', null, label));
      var select = el('select');
      values.forEach(function (v) { var o = el('option', null, v); o.value = v; select.appendChild(o); });
      select.value = value || values[0];
      grid.appendChild(select);
      return select;
    }

    function checkboxInput(grid, label, checked) {
      grid.appendChild(el('label', null, label));
      var box = el('input');
      box.type = 'checkbox';
      box.checked = !!checked;
      grid.appendChild(box);
      return box;
    }

    var activeForm = null;

    function editConnection(existing, protocol) {
      if ((existing && existing.protocol === 'git') || protocol === 'git') {
        editGitConnection(existing);
        return;
      }
      if (activeForm) { activeForm.remove(); }
      var c = existing || {
        connectionId: '', displayName: '', protocol: protocol, host: '', port: 0, userName: '',
        timeoutSeconds: 30, maxConnections: 4, encryption: 'Explicit', allowUnencrypted: false,
        dataConnectionMode: 'AutoPassive', dataChannelProtection: 'Private', tlsProtocols: 'Tls12AndTls13',
        certificateValidation: 'System', serverCertificateThumbprint: '', allowInsecureCertificate: false,
        listingParser: 'Auto', encoding: 'UTF8', authentication: 'Password', hostKeyFingerprint: '', keepAliveSeconds: 30
      };
      var isSftp = (c.protocol === 'sftp');
      var form = el('div', 'admin-form');
      activeForm = form;
      form.appendChild(el('div', 'admin-hint', isSftp ? 'SFTP connection (SSH)' : 'FTP / FTPS connection'));
      var grid = el('div', 'mount-settings');
      form.appendChild(grid);

      // the essentials - everything else has secure defaults
      var nameInput = labeledInput(grid, 'Display name', c.displayName, isSftp ? 'e.g. Backup server' : 'e.g. Web hosting');
      var hostInput = labeledInput(grid, 'Host', c.host, 'server name or IP address');
      var userInput = labeledInput(grid, 'User name', c.userName, isSftp ? '' : 'empty = anonymous');
      var passwordInput = labeledInput(grid, 'Password', '', existing && existing.hasPassword ? '(unchanged)' : '', 'password');

      var fingerprintInput = null;
      if (isSftp) {
        grid.appendChild(el('label', null, 'Host key fingerprint'));
        var fingerprintRow = el('div', 'input-with-info');
        fingerprintInput = el('input');
        fingerprintInput.value = c.hostKeyFingerprint || '';
        fingerprintInput.placeholder = 'SHA256:... (use \'Fetch\' and verify it with the server admin)';
        fingerprintRow.appendChild(fingerprintInput);
        var probeButton = el('button', null, 'Fetch\u2026');
        probeButton.title = 'Reads the host key from the server - confirm it only if it matches the expected fingerprint';
        fingerprintRow.appendChild(probeButton);
        grid.appendChild(fingerprintRow);
        probeButton.onclick = function () {
          formError.textContent = 'Reading host key\u2026';
          admin('ProbeSftpHostKey', { host: hostInput.value, port: parseInt(portInput.value, 10) || 0 }).then(function (fingerprint) {
            formError.textContent = '';
            if (confirm('The server presents the host key\n\n' + fingerprint + '\n\nTrust this key? (compare it with the fingerprint provided by the server admin)')) {
              fingerprintInput.value = fingerprint;
            }
          }).catch(function (err) { formError.textContent = err.message; });
        };
      }

      var advanced = el('details', 'admin-advanced');
      advanced.appendChild(el('summary', null, 'Advanced settings'));
      var advancedGrid = el('div', 'mount-settings');
      advanced.appendChild(advancedGrid);
      form.appendChild(advanced);

      var portInput = labeledInput(advancedGrid, 'Port', c.port ? String(c.port) : '', isSftp ? '22' : '21 (990 for implicit FTPS)');
      var clearPasswordBox = checkboxInput(advancedGrid, 'Remove stored password', false);
      var timeoutInput = labeledInput(advancedGrid, 'Timeout (seconds)', String(c.timeoutSeconds || 30), '30');
      var maxConnectionsInput = labeledInput(advancedGrid, 'Max. parallel connections', String(c.maxConnections || 4), '4');

      var fields = {};
      if (isSftp) {
        fields.authentication = selectInput(advancedGrid, 'Authentication', ['Password', 'PrivateKey', 'PrivateKeyAndPassword', 'KeyboardInteractive'], c.authentication);
        advancedGrid.appendChild(el('label', null, 'Private key'));
        fields.privateKey = el('textarea');
        fields.privateKey.rows = 4;
        fields.privateKey.placeholder = existing && existing.hasPrivateKey ? '(unchanged)' : '-----BEGIN OPENSSH PRIVATE KEY----- ...';
        advancedGrid.appendChild(fields.privateKey);
        fields.passphrase = labeledInput(advancedGrid, 'Key passphrase', '', 'only together with a new key', 'password');
        fields.keepAlive = labeledInput(advancedGrid, 'Keep-alive (seconds)', String(c.keepAliveSeconds), '30 (0 = off)');
        fields.authentication.onchange = function () { advanced.open = true; };
      } else {
        fields.encryption = selectInput(advancedGrid, 'Encryption', ['Explicit', 'Implicit', 'ExplicitIfAvailable', 'None'], c.encryption);
        fields.allowUnencrypted = checkboxInput(advancedGrid, 'Allow unencrypted (insecure!)', c.allowUnencrypted);
        fields.dataConnectionMode = selectInput(advancedGrid, 'Data connection', ['AutoPassive', 'Passive', 'Active'], c.dataConnectionMode);
        fields.dataChannelProtection = selectInput(advancedGrid, 'Data channel protection', ['Private', 'Clear'], c.dataChannelProtection);
        fields.tlsProtocols = selectInput(advancedGrid, 'TLS versions', ['Tls12AndTls13', 'Tls12', 'Tls13'], c.tlsProtocols);
        fields.certificateValidation = selectInput(advancedGrid, 'Certificate validation', ['System', 'Pinned', 'AcceptAny'], c.certificateValidation);
        fields.thumbprint = labeledInput(advancedGrid, 'Pinned certificate (SHA-256)', c.serverCertificateThumbprint, 'only for \'Pinned\'');
        fields.allowInsecureCertificate = checkboxInput(advancedGrid, 'Allow \'AcceptAny\' (insecure!)', c.allowInsecureCertificate);
        fields.clientCertificate = labeledInput(advancedGrid, 'Client certificate (PFX, base64)', '', existing && existing.hasClientCertificate ? '(unchanged)' : 'optional');
        fields.clientCertificatePassword = labeledInput(advancedGrid, 'Client certificate password', '', '', 'password');
        fields.clearClientCertificate = checkboxInput(advancedGrid, 'Remove stored client certificate', false);
        fields.listingParser = selectInput(advancedGrid, 'Listing parser', ['Auto', 'Mlsd', 'Unix', 'Windows'], c.listingParser);
        fields.encoding = selectInput(advancedGrid, 'Encoding', ['UTF8', 'Latin1'], c.encoding);
        fields.encryption.onchange = function () { if (fields.encryption.value === 'Implicit' && !portInput.value) { portInput.placeholder = '990'; } };
      }

      var formError = el('div', 'error-list');
      form.appendChild(formError);
      var saveButton = el('button', 'primary', 'Save connection');
      var cancelButton = el('button', null, 'Cancel');
      form.appendChild(saveButton);
      form.appendChild(cancelButton);
      cancelButton.onclick = function () { form.remove(); };

      saveButton.onclick = function () {
        formError.textContent = '';
        var connection = {
          connectionId: c.connectionId, displayName: nameInput.value, protocol: c.protocol,
          host: hostInput.value, port: parseInt(portInput.value, 10) || 0, userName: userInput.value,
          password: passwordInput.value, clearPassword: clearPasswordBox.checked,
          timeoutSeconds: parseInt(timeoutInput.value, 10) || 30, maxConnections: parseInt(maxConnectionsInput.value, 10) || 4
        };
        if (isSftp) {
          connection.hostKeyFingerprint = fingerprintInput.value;
          connection.authentication = fields.authentication.value;
          connection.privateKey = fields.privateKey.value;
          connection.privateKeyPassphrase = fields.passphrase.value;
          connection.keepAliveSeconds = parseInt(fields.keepAlive.value, 10) || 0;
        } else {
          connection.encryption = fields.encryption.value;
          connection.allowUnencrypted = fields.allowUnencrypted.checked;
          connection.dataConnectionMode = fields.dataConnectionMode.value;
          connection.dataChannelProtection = fields.dataChannelProtection.value;
          connection.tlsProtocols = fields.tlsProtocols.value;
          connection.certificateValidation = fields.certificateValidation.value;
          connection.serverCertificateThumbprint = fields.thumbprint.value;
          connection.allowInsecureCertificate = fields.allowInsecureCertificate.checked;
          connection.clientCertificatePfxBase64 = fields.clientCertificate.value;
          connection.clientCertificatePassword = fields.clientCertificatePassword.value;
          connection.clearClientCertificate = fields.clearClientCertificate.checked;
          connection.listingParser = fields.listingParser.value;
          connection.encoding = fields.encoding.value;
        }
        admin('SaveRemoteConnection', { connection: connection }).then(function (error) {
          if (error) { formError.textContent = error; advanced.open = true; return; }
          form.remove();
          connectionsChanged();
        }).catch(function (err) { formError.textContent = err.message; });
      };

      section.insertBefore(form, errorLine);
      nameInput.focus();
    }

    // Git: plain Git smart HTTP (no platform specific API) - an access token (PAT) as password works with every Git server
    function editGitConnection(existing) {
      if (activeForm) { activeForm.remove(); }
      var c = existing || {
        connectionId: '', displayName: '', protocol: 'git', repositoryUrl: '', branch: '', userName: '',
        authentication: 'Token', readOnly: false, commitAuthorName: '', commitAuthorEmail: '',
        allowUnencrypted: false, timeoutSeconds: 100, maxConnections: 4
      };
      var form = el('div', 'admin-form');
      activeForm = form;
      form.appendChild(el('div', 'admin-hint',
        'Git repository (any Git server with HTTPS access, e.g. GitHub, Azure DevOps, GitLab, Gitea - no local clone). ' +
        'Every change is committed and pushed immediately.'));
      var grid = el('div', 'mount-settings');
      form.appendChild(grid);

      var nameInput = labeledInput(grid, 'Display name', c.displayName, 'e.g. Documentation repository');
      var urlInput = labeledInput(grid, 'Repository URL', c.repositoryUrl, 'https://host/org/repo.git (the URL used for \'git clone\')');
      var branchInput = labeledInput(grid, 'Branch', c.branch, 'empty = default branch');
      var authenticationSelect = selectInput(grid, 'Authentication', ['Token', 'Bearer', 'Anonymous'], c.authentication);
      var userInput = labeledInput(grid, 'User name', c.userName, 'optional (most servers ignore it for tokens)');
      var passwordInput = labeledInput(grid, 'Access token / password', '', existing && existing.hasPassword ? '(unchanged)' : 'e.g. a personal access token', 'password');
      var readOnlyBox = checkboxInput(grid, 'Read-only (no commits)', c.readOnly);

      function updateAuthenticationFields() {
        var isAnonymous = (authenticationSelect.value === 'Anonymous');
        var isBearer = (authenticationSelect.value === 'Bearer');
        userInput.disabled = isAnonymous || isBearer;
        passwordInput.disabled = isAnonymous;
      }
      authenticationSelect.onchange = updateAuthenticationFields;
      updateAuthenticationFields();

      var advanced = el('details', 'admin-advanced');
      advanced.appendChild(el('summary', null, 'Advanced settings'));
      var advancedGrid = el('div', 'mount-settings');
      advanced.appendChild(advancedGrid);
      form.appendChild(advanced);

      var authorNameInput = labeledInput(advancedGrid, 'Commit author name', c.commitAuthorName, 'AFS GitConnector');
      var authorEmailInput = labeledInput(advancedGrid, 'Commit author e-mail', c.commitAuthorEmail, 'afs-gitconnector@localhost');
      var clearPasswordBox = checkboxInput(advancedGrid, 'Remove stored token', false);
      var allowUnencryptedBox = checkboxInput(advancedGrid, 'Allow HTTP URLs (insecure!)', c.allowUnencrypted);
      var timeoutInput = labeledInput(advancedGrid, 'Timeout (seconds)', String(c.timeoutSeconds || 100), '100');
      var maxConnectionsInput = labeledInput(advancedGrid, 'Max. parallel operations', String(c.maxConnections || 4), '4');

      var formError = el('div', 'error-list');
      form.appendChild(formError);
      var saveButton = el('button', 'primary', 'Save connection');
      var cancelButton = el('button', null, 'Cancel');
      form.appendChild(saveButton);
      form.appendChild(cancelButton);
      cancelButton.onclick = function () { form.remove(); };

      saveButton.onclick = function () {
        formError.textContent = '';
        var connection = {
          connectionId: c.connectionId, displayName: nameInput.value, protocol: 'git',
          repositoryUrl: urlInput.value, branch: branchInput.value, authentication: authenticationSelect.value,
          userName: userInput.value, password: passwordInput.value, clearPassword: clearPasswordBox.checked,
          readOnly: readOnlyBox.checked, commitAuthorName: authorNameInput.value, commitAuthorEmail: authorEmailInput.value,
          allowUnencrypted: allowUnencryptedBox.checked,
          timeoutSeconds: parseInt(timeoutInput.value, 10) || 100, maxConnections: parseInt(maxConnectionsInput.value, 10) || 4
        };
        admin('SaveRemoteConnection', { connection: connection }).then(function (error) {
          if (error) { formError.textContent = error; return; }
          form.remove();
          connectionsChanged();
        }).catch(function (err) { formError.textContent = err.message; });
      };

      section.insertBefore(form, errorLine);
      nameInput.focus();
    }

    addFtp.onclick = function () { editConnection(null, 'ftp'); };
    addSftp.onclick = function () { editConnection(null, 'sftp'); };
    addGit.onclick = function () { editConnection(null, 'git'); };
    refresh();
  }

  // ------------------------------------------------------------------ keyboard

  function onListKeyDown(e) {
    var ctrl = e.ctrlKey || e.metaKey;
    var focusEntry = state.focusIndex >= 0 ? state.view[state.focusIndex] : null;

    switch (e.key) {
      case 'ArrowDown': moveFocus(state.focusIndex + thumbColumnCount(), e); break;
      case 'ArrowUp': moveFocus(state.focusIndex < 0 ? 0 : state.focusIndex - thumbColumnCount(), e); break;
      case 'ArrowRight':
        if (state.viewMode !== 'thumbs') { return; }
        moveFocus(state.focusIndex + 1, e);
        break;
      case 'ArrowLeft':
        if (state.viewMode !== 'thumbs') { return; }
        moveFocus(state.focusIndex < 0 ? 0 : state.focusIndex - 1, e);
        break;
      case 'Home': moveFocus(0, e); break;
      case 'End': moveFocus(state.view.length - 1, e); break;
      case 'PageDown': moveFocus(state.focusIndex + visibleRowCount(), e); break;
      case 'PageUp': moveFocus(state.focusIndex - visibleRowCount(), e); break;
      case 'Enter':
        if (selectedEntries().length === 1 && focusEntry) { openEntry(focusEntry); }
        else if (selectedEntries().length > 1) { downloadSelection(); }
        break;
      case 'Backspace': goUp(); break;
      case 'Delete': deleteSelection(); break;
      case 'F2': beginRename(); break;
      case ' ':
        if (ctrl && state.focusIndex >= 0) {
          if (state.selection[state.focusIndex]) { delete state.selection[state.focusIndex]; } else { state.selection[state.focusIndex] = true; }
          updateRowClasses();
        } else if (state.focusIndex >= 0 && !state.selection[state.focusIndex]) {
          state.selection[state.focusIndex] = true;
          updateRowClasses();
        }
        break;
      case 'ContextMenu': {
        var row = $('listBody').children[state.focusIndex];
        var r = row ? row.getBoundingClientRect() : $('listPane').getBoundingClientRect();
        if (selectedEntries().length) { showItemContextMenu(r.left + 30, r.bottom); } else { showFolderContextMenu(state.currentPath, r.left + 30, r.top + 30); }
        break;
      }
      default:
        if (ctrl && e.key.toLowerCase() === 'a') { selectAll(); break; }
        if (ctrl && e.shiftKey && e.key.toLowerCase() === 'c') { copyPathsToTextClipboard(); break; }
        if (ctrl && e.key.toLowerCase() === 'c') { clipboardSet('copy'); break; }
        if (ctrl && e.key.toLowerCase() === 'x') { clipboardSet('cut'); break; }
        if (ctrl && e.key.toLowerCase() === 'v') { clipboardPaste(null); break; }
        if (!ctrl && !e.altKey && e.key.length === 1) { typeAheadSelect(e.key); break; }
        return;
    }
    e.preventDefault();
  }

  function onGlobalKeyDown(e) {
    var ctrl = e.ctrlKey || e.metaKey;
    var inInput = e.target.tagName === 'INPUT' || e.target.tagName === 'SELECT' || e.target.tagName === 'TEXTAREA';

    if (e.altKey && e.key === 'ArrowLeft') { goBack(); e.preventDefault(); return; }
    if (e.altKey && e.key === 'ArrowRight') { goForward(); e.preventDefault(); return; }
    if (e.altKey && e.key === 'ArrowUp') { goUp(); e.preventDefault(); return; }
    if (e.key === 'F5') { refreshAll(null); e.preventDefault(); return; }
    if (ctrl && e.key.toLowerCase() === 'l') { editAddress(); e.preventDefault(); return; }
    if (ctrl && e.key.toLowerCase() === 'f') { $('searchInput').focus(); $('searchInput').select(); e.preventDefault(); return; }
    if (ctrl && e.key.toLowerCase() === 'u') { $('uploadInput').click(); e.preventDefault(); return; }
    if (ctrl && e.shiftKey && e.key.toLowerCase() === 'n') { newFolder(); e.preventDefault(); return; }
    if (e.key === 'Escape' && !inInput) {
      if (state.clipboard) { state.clipboard = null; renderList(); }
      return;
    }
  }

  // ------------------------------------------------------------------ wiring

  function initSplitter() {
    var splitter = $('splitter'), tree = $('tree');
    var saved = parseInt(localStorage.getItem('afs.treeWidth') || '0', 10);
    if (saved > 0) { tree.style.width = saved + 'px'; }
    splitter.addEventListener('mousedown', function (e) {
      e.preventDefault();
      var startX = e.clientX, startWidth = tree.offsetWidth;
      function onMove(ev) {
        var width = Math.max(120, Math.min(window.innerWidth - 200, startWidth + ev.clientX - startX));
        tree.style.width = width + 'px';
      }
      function onUp() {
        document.removeEventListener('mousemove', onMove);
        document.removeEventListener('mouseup', onUp);
        localStorage.setItem('afs.treeWidth', String(tree.offsetWidth));
      }
      document.addEventListener('mousemove', onMove);
      document.addEventListener('mouseup', onUp);
    });
  }

  function init() {
    $('btnBack').onclick = goBack;
    $('btnForward').onclick = goForward;
    $('btnUp').onclick = goUp;
    $('btnRefresh').onclick = function () { refreshAll(null); };
    $('btnNewFolder').onclick = newFolder;
    $('btnUpload').onclick = function () { $('uploadInput').click(); };
    $('btnMounts').onclick = showMountsDialog;
    document.addEventListener('click', onExternalLinkClick, true);
    $('btnViewDetails').onclick = function () { setViewMode('details'); $('listPane').focus(); };
    $('btnViewThumbs').onclick = function () { setViewMode('thumbs'); $('listPane').focus(); };
    $('listPane').addEventListener('wheel', onListWheel, { passive: false });
    $('uploadInput').onchange = function () {
      uploadFiles(this.files, state.currentPath);
      this.value = '';
    };

    $('breadcrumb').onclick = editAddress;
    $('addressInput').onkeydown = function (e) {
      if (e.key === 'Enter') { endEditAddress(true); e.preventDefault(); }
      if (e.key === 'Escape') { endEditAddress(false); e.preventDefault(); }
      e.stopPropagation();
    };
    $('addressInput').onblur = function () { endEditAddress(false); };

    $('searchInput').oninput = function () {
      clearTimeout(searchTimer);
      searchTimer = setTimeout(runSearch, 350);
    };
    $('searchInput').onkeydown = function (e) {
      if (e.key === 'Enter') { clearTimeout(searchTimer); runSearch(); $('listPane').focus(); e.preventDefault(); }
      if (e.key === 'Escape') { this.value = ''; clearTimeout(searchTimer); runSearch(); $('listPane').focus(); e.preventDefault(); }
      if (e.key === 'ArrowDown') { $('listPane').focus(); moveFocus(0, {}); e.preventDefault(); }
      e.stopPropagation();
    };

    document.querySelectorAll('table.list thead th').forEach(function (th) {
      th.onclick = function () {
        if (state.sortKey === th.dataset.sort) { state.sortDesc = !state.sortDesc; } else { state.sortKey = th.dataset.sort; state.sortDesc = false; }
        var selected = selectedPaths();
        if (sortRequiresDetails()) {
          var generation = state.listGeneration;
          loadAllPendingDetails(generation).then(function () {
            if (generation === state.listGeneration) { applyView(selected); }
          });
          return;
        }
        applyView(selected);
      };
    });

    $('listPane').addEventListener('scroll', scheduleDetailLoading, { passive: true });
    window.addEventListener('resize', scheduleDetailLoading);

    var pane = $('listPane');
    pane.addEventListener('mousedown', function (e) {
      hideMenu();
      if (e.target.tagName === 'INPUT' || e.target.closest('thead')) { return; }
      var index = rowIndexFromEvent(e);
      pane.focus();
      if (e.button === 0) {
        if (index < 0) {
          clickSelect(-1, e);
          startRubberBand(e);
        } else if (!(state.selection[index] && !e.ctrlKey && !e.shiftKey)) {
          clickSelect(index, e);
        }
      } else if (e.button === 2 && index >= 0 && !state.selection[index]) {
        clickSelect(index, {});
      }
    });
    pane.addEventListener('click', function (e) {
      // a click on an already selected row (without modifiers) reduces the selection to this row
      var index = rowIndexFromEvent(e);
      if (index >= 0 && !e.ctrlKey && !e.shiftKey && state.selection[index] && selectedEntries().length > 1) {
        clickSelect(index, e);
      }
    });
    pane.addEventListener('dblclick', function (e) {
      var index = rowIndexFromEvent(e);
      if (index >= 0) { openEntry(state.view[index]); }
    });
    pane.addEventListener('contextmenu', function (e) {
      e.preventDefault();
      var index = rowIndexFromEvent(e);
      if (index >= 0) { showItemContextMenu(e.clientX, e.clientY); } else { state.selection = {}; updateRowClasses(); showFolderContextMenu(state.currentPath, e.clientX, e.clientY); }
    });
    pane.addEventListener('keydown', onListKeyDown);

    document.addEventListener('keydown', onGlobalKeyDown);
    document.addEventListener('mousedown', function (e) {
      if (!$('contextMenu').contains(e.target)) { hideMenu(); }
    });
    window.addEventListener('blur', hideMenu);
    window.addEventListener('resize', hideMenu);
    document.addEventListener('mouseup', function (e) {
      if (e.button === 3) { goBack(); e.preventDefault(); }
      if (e.button === 4) { goForward(); e.preventDefault(); }
    });

    initSplitter();
    initListDragAndDrop();

    // provider icons are optional -> failures only lead to generic symbols
    var providerTypesLoaded = api.providerTypes().then(applyProviderTypes).catch(function () { });

    api.hostInfo().then(function (hostInfo) {
      state.hostInfo = hostInfo || {};
      document.title = 'AFS-Explorer \u00B7 ' + (state.hostInfo.hostDisplayName || '');
      $('btnMounts').classList.toggle('hidden', !state.hostInfo.canConfigureMounts);
    }).catch(handleError).then(function () {
      return providerTypesLoaded;
    }).then(function () {
      var startPath = decodeURIComponent((location.hash || '').replace(/^#/, '')) || '/';
      return buildTree().then(function () { return navigate(startPath); });
    }).then(function () {
      pane.focus();
    });

    window.addEventListener('hashchange', function () {
      var p = decodeURIComponent(location.hash.replace(/^#/, '')) || '/';
      if (p !== state.currentPath) { navigate(p); }
    });
  }

  document.addEventListener('DOMContentLoaded', init);
})();
