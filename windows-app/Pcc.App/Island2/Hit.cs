// What a spot on the island does when clicked. Same list as NotchPixel's hit kinds (so ported
// drawing code maps 1:1), plus PCC's own at the end.
namespace Pcc.App.Island2;

enum Hit
{
    None, Body, PlayPause, Next, Previous, Progress, Notification, WidgetSettings, ChatShow, ChatStop, Lyrics, Tab, ShelfItem, ShelfRemove, ShelfClear, ClipboardItem, ClipboardRemove, ClipboardClear, TimerToggle, TimerReset, TimerShorter, TimerLonger, MicToggle, ShelfShare, Settings, StopRecording, BrightnessSlider, VolumeSlider, NightLightToggle, MuteToggle, BluetoothToggle, WiFiToggle, FocusToggle, PowerModeChip, CallOutput, CallPreview, CallJoin, CallTestMic, CallTestSound, Screenshot, Snip, ScreenRecord, LaunchSlot, CaptureBack, CaptureTab, CaptureGridToggle, CaptureCard, CaptureCopy, CaptureFolder, CaptureOpen, CaptureTake, CapturePrevious, CaptureNext, NoticeItem, NoticeRemove, NoticeClear, DeckToggle, DeckAddPhone, DeckCancelCode, DeckAllow, DeckRefuse, DeckRemovePhone, DeckNetwork, DeckTutorial, DeckGetApp, DeckAppBack, DeckAppStore, DeckPlayStore, WebTile, WebUnpin, WebHide, WebStop, ShelfToPhone, ShelfFromPhone, CallInput, DevicePick, DevicePickerClose, ClipboardPin, RemindersOpen, RemindersClose, ReminderDone, ReminderAdd, ReminderNew, ReminderSnooze, ReminderDismiss, TodoToggle, TodoAdd, TodoScroll, PhotoOpen, NoteOpen, CalcOpen, SiteOpen, TrialBuy, TrialShelf, AgentPill, AgentRow, AgentsClear, AgentBack, AgentReply, AgentStop, AgentNew, AgentTerminal, AlbumBackground, MusicVolume, MusicMute, MusicSource, StripPrevious, StripNext, ClipboardText, ClipboardFilter, ClipboardLayout, ClipboardSnippet, SnippetItem, SnippetRemove, NoticeOpen, NoticeScrollbar, PrivacyDot, NoticeIcon, NoticeStackPrevious, NoticeStackNext, NoticeStackCollapse, ShelfSelect, ShelfSelectAll,
    // PCC's own
    MailItem, MailOpen, TodayItem, PhoneRemote, ControlsSettings, WifiPick, OpenPcc,
    MessageItem, MessageRead, MessagesOpen, AgentConnect,
    PccTile, LaunchUnpin,
    ComposeMode, ComposeInput, ComposeSend, ComposeNudge,
}
