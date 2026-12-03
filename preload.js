const { contextBridge, ipcRenderer } = require('electron');

contextBridge.exposeInMainWorld('pcc', {
  getSystemInfo: () => ipcRenderer.invoke('get-system-info'),
  showNotification: (title, body) => ipcRenderer.invoke('show-notification', { title, body }),
  getAutostartStatus: () => ipcRenderer.invoke('get-autostart-status'),
  setAutostart: (enable) => ipcRenderer.invoke('set-autostart', enable),

  // Data backup
  exportData: (data) => ipcRenderer.invoke('export-data', data),
  backupData: (data, reason) => ipcRenderer.invoke('backup-data', { data, reason }),
  openBackupsFolder: () => ipcRenderer.invoke('open-backups-folder'),
  pickImportFile: () => ipcRenderer.invoke('pick-import-file'),
  applyImport: () => ipcRenderer.invoke('apply-import'),

  // Quick Launcher (URL or local app)
  pickAppFile: () => ipcRenderer.invoke('pick-app-file'),
  launchItem: (type, target) => ipcRenderer.invoke('launch-item', { type, target }),

  // Games Library
  getGamesConfig: () => ipcRenderer.invoke('get-games-config'),
  pickGamesFolder: () => ipcRenderer.invoke('pick-games-folder'),
  scanGames: (force) => ipcRenderer.invoke('scan-games', !!force),
  launchGame: (exePath) => ipcRenderer.invoke('launch-game', exePath),
  onGameSessionEnded: (callback) => {
    ipcRenderer.on('game-session-ended', (event, data) => callback(data));
  },

  // Mail scan
  getMailConfig: () => ipcRenderer.invoke('get-mail-config'),
  setMailConfig: (config) => ipcRenderer.invoke('set-mail-config', config),
  islandSnooze: (minutes) => ipcRenderer.invoke('island-snooze', minutes),
  testMailLogin: () => ipcRenderer.invoke('test-mail-login'),
  scanEmail: (knownKeys) => ipcRenderer.invoke('scan-email', knownKeys),
  clearLegacyMailSenders: () => ipcRenderer.invoke('clear-legacy-mail-senders'),

  // Appearance
  getSystemAccent: () => ipcRenderer.invoke('get-system-accent'),
  setThemeSource: (source) => ipcRenderer.invoke('set-theme-source', source),
  setAppName: (name) => ipcRenderer.invoke('set-app-name', name),
  getCustomImage: (kind) => ipcRenderer.invoke('get-custom-image', kind),
  pickCustomImage: (kind) => ipcRenderer.invoke('pick-custom-image', kind),
  removeCustomImage: (kind) => ipcRenderer.invoke('remove-custom-image', kind),

  // Sounds and actions (sounds.js)
  pickSoundFile: () => ipcRenderer.invoke('pick-sound-file'),
  soundFileUrl: (id) => ipcRenderer.invoke('sound-file-url', id),
  removeSoundFile: (id) => ipcRenderer.invoke('remove-sound-file', id),
  isDevDevice: () => ipcRenderer.invoke('is-dev-device'),
  getWindowsWallpaper: () => ipcRenderer.invoke('get-windows-wallpaper'),
  onPowerMoment: (callback) => ipcRenderer.on('power-moment', (event, moment) => callback(moment)),
  islandCelebrate: (kind) => ipcRenderer.send('island-celebrate', kind),

  // Messages between devices
  messagesConfigure: (config) => ipcRenderer.invoke('messages-configure', config),
  messagesSend: (message) => ipcRenderer.invoke('messages-send', message),
  messagesBroadcast: (text) => ipcRenderer.invoke('messages-broadcast', text),
  messagesRead: (marks) => ipcRenderer.invoke('messages-read', marks),
  onMessage: (callback) => ipcRenderer.on('message-received', (event, message) => callback(message)),

  // Feedback to the developer
  feedbackSend: (report) => ipcRenderer.invoke('feedback-send', report),
  feedbackStatus: () => ipcRenderer.invoke('feedback-status'),
  feedbackList: () => ipcRenderer.invoke('feedback-list'),
  feedbackMark: (id, done) => ipcRenderer.invoke('feedback-mark', { id, done }),
  onFeedbackReceived: (callback) => ipcRenderer.on('feedback-received', (event, report) => callback(report)),
  onFeedbackDelivered: (callback) => ipcRenderer.on('feedback-delivered', (event, status) => callback(status)),

  // Quotes
  fetchQuotes: () => ipcRenderer.invoke('fetch-quotes'),

  // Evaluation pattern as a Word document; opening it afterwards
  exportEvaluationDocx: (data) => ipcRenderer.invoke('export-evaluation-docx', data),
  openExportedFile: (filePath) => ipcRenderer.invoke('open-path', filePath),
  importWordTables: () => ipcRenderer.invoke('import-word-tables'),

  // Sync between your own devices (sync.js)
  syncStatus: () => ipcRenderer.invoke('sync-status'),
  syncStart: () => ipcRenderer.invoke('sync-start'),
  syncSend: (message) => ipcRenderer.invoke('sync-send', message),
  syncCreate: () => ipcRenderer.invoke('sync-create'),
  syncJoin: (code) => ipcRenderer.invoke('sync-join', code),
  syncLeave: () => ipcRenderer.invoke('sync-leave'),
  syncShowCode: () => ipcRenderer.invoke('sync-show-code'),
  syncQr: (real) => ipcRenderer.invoke('sync-qr', !!real),
  syncRename: (name) => ipcRenderer.invoke('sync-rename', name),
  onSyncReceived: (callback) => ipcRenderer.on('sync-received', (event, message) => callback(message)),
  onSyncDevices: (callback) => ipcRenderer.on('sync-devices', (event, devices) => callback(devices)),

  // Settings > Performance
  perfConfigure: (config) => ipcRenderer.invoke('perf-configure', config),
  perfUsage: () => ipcRenderer.invoke('perf-usage'),

  // Floating island
  islandConfigure: (config) => ipcRenderer.invoke('island-configure', config),
  islandState: (state) => ipcRenderer.send('island-state', state),
  onIslandAction: (callback) => ipcRenderer.on('island-action', (event, action) => callback(action)),

  // Desktop mode (a dashboard on the wallpaper)
  desktopConfigure: (config) => ipcRenderer.invoke('desktop-configure', config),
  desktopState: (state) => ipcRenderer.send('desktop-state', state),

  // About
  getAppVersion: () => ipcRenderer.invoke('get-app-version'),
  checkForUpdates: () => ipcRenderer.invoke('check-for-updates'),
  getUpdateStatus: () => ipcRenderer.invoke('get-update-status'),
  onUpdateStatus: (callback) => ipcRenderer.on('update-status', (event, status) => callback(status)),
  updateDownload: () => ipcRenderer.invoke('update-download'),
  updateInstall: () => ipcRenderer.invoke('update-install'),

  // Digiicampus timetable sync
  campusStatus: () => ipcRenderer.invoke('campus-status'),
  campusData: () => ipcRenderer.invoke('campus-data'),
  campusConnect: () => ipcRenderer.invoke('campus-connect'),
  campusSync: (options) => ipcRenderer.invoke('campus-sync', options),
  campusDisconnect: () => ipcRenderer.invoke('campus-disconnect'),

  // Console panel
  getLogHistory: () => ipcRenderer.invoke('get-log-history'),
  onLogEntry: (callback) => {
    ipcRenderer.on('log-entry', (event, entry) => callback(entry));
  },

  // Global hotkey
  getHotkey: () => ipcRenderer.invoke('get-hotkey'),
  setHotkey: (accelerator) => ipcRenderer.invoke('set-hotkey', accelerator),
});

