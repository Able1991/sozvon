// Menu bar icon and its menu, plus the app's main menu (visible while a window is open).
// The menu is built on open (menuNeedsUpdate); once a second only the timer line changes.

import AppKit
import ServiceManagement
import SozvonCore

/// Menu item with a closure instead of a selector.
final class ActionMenuItem: NSMenuItem {
    private let handler: () -> Void

    init(_ title: String, key: String = "", handler: @escaping () -> Void) {
        self.handler = handler
        super.init(title: title, action: #selector(fire), keyEquivalent: key)
        target = self
    }

    @available(*, unavailable)
    required init(coder: NSCoder) { fatalError("init(coder:) is not used") }

    @objc private func fire() { handler() }
}

/// What the menu can do: everything except display is delegated to the owner.
@MainActor
struct MenuActions {
    var toggleRecording: () -> Void
    var editInfo: () -> Void
    var mark: () -> Void
    var showSetup: () -> Void
    var openLast: () -> Void
    var redoLast: () -> Void
    var showCalls: () -> Void
    var showProjects: () -> Void
    var showSettings: () -> Void
    var togglePanel: () -> Void
    var openUpdate: () -> Void
    /// Open "What was the call about?" for the oldest call waiting for its description.
    var describePending: () -> Void
    var quit: () -> Void
}

/// What to show in the menu right now.
@MainActor
struct MenuSnapshot {
    var recording: RecordingState
    var processing: Bool
    /// Time left for the running transcription, and for the whole queue when several calls wait.
    var estimate: String?
    var queueEstimate: String?
    var engineUpdating: Bool
    var engine: EngineState
    /// A new version found and not installed yet.
    var update: String?
    /// That version is already downloaded: one restart installs it.
    var updateReady = false
    var hasLastTranscript: Bool
    var canRedoLast: Bool
    var panelEnabled: Bool
    /// Calls waiting for their description ("Later").
    var pendingInfo: Int = 0
    /// The setup assistant was finished (until then the menu offers only it, updates and Quit).
    var setupDone = true
}

@MainActor
final class MenuController: NSObject, NSMenuDelegate {
    private var item = NSStatusBar.system.statusItem(withLength: NSStatusItem.variableLength)
    private let menu = NSMenu()
    private let actions: MenuActions
    private let snapshot: () -> MenuSnapshot
    private weak var header: NSMenuItem?

    init(actions: MenuActions, snapshot: @escaping () -> MenuSnapshot) {
        self.actions = actions
        self.snapshot = snapshot
        super.init()
        menu.autoenablesItems = false
        menu.delegate = self
        item.menu = menu
        stateChanged()
        // The quiet-icon toggle in Settings writes the defaults. Any defaults write posts this, on the writer's
        // thread: hop to the main queue and redraw only when the quiet-icon flag itself changed.
        defaultsObserver = NotificationCenter.default.addObserver(
            forName: UserDefaults.didChangeNotification, object: nil, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated {
                guard let self else { return }
                let quiet = UserDefaults.standard.bool(forKey: QuietIcon.defaultsKey)
                if quiet != self.quietIcon { self.stateChanged() }
            }
        }
        // A full menu bar leaves the icon out: look a little after launch (the menu bar is still filling up
        // then) and whenever the screens change.
        #if SOZVON_PREVIEW
        // Test builds drive the status item themselves: no moving it under them.
        guard UserDefaults.standard.bool(forKey: "menuBarCheck") else { return }
        #endif
        mainAfter(8) { [weak self] in self?.checkIconVisible() }
        screensObserver = NotificationCenter.default.addObserver(
            forName: NSApplication.didChangeScreenParametersNotification, object: nil, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated {
                mainAfter(3) { [weak self] in self?.checkIconVisible() }
            }
        }
    }

    private var screensObserver: NSObjectProtocol?
    /// Told when the icon stays hidden even at the right edge.
    var onIconHidden: () -> Void = {}

    /// The icon can't be seen: no room in the menu bar, or under the camera.
    var iconHidden: Bool {
        guard let window = item.button?.window, let screen = window.screen else { return true }
        let notch = MenuBarIcon.notch(screen: screen.frame,
                                      left: screen.auxiliaryTopLeftArea, right: screen.auxiliaryTopRightArea)
        return MenuBarIcon.isHidden(frame: window.frame, onScreen: window.occlusionState.contains(.visible)
                                        && screen.frame.intersects(window.frame), notch: notch)
    }

    /// Hidden: move the icon to the right edge once; still hidden: tell the user once. Seen again: start over.
    /// Twice a few seconds apart before acting, so a passing state (the screen waking, a space switching) is not taken
    /// for a full menu bar. Not while the menu bar is hidden (full screen, auto-hide).
    func checkIconVisible(confirmed: Bool = false) {
        let d = UserDefaults.standard
        if d.bool(forKey: "_HIHideMenuBar") || !NSMenu.menuBarVisible() || CGDisplayIsAsleep(CGMainDisplayID()) != 0
            || (CGSessionCopyCurrentDictionary() as? [String: Any])?["CGSSessionScreenIsLocked"] as? Bool == true { return }
        let hidden = iconHidden
        if hidden && !confirmed {
            mainAfter(4) { [weak self] in self?.checkIconVisible(confirmed: true) }
            return
        }
        switch MenuBarIcon.next(hidden: hidden, moved: d.bool(forKey: MenuBarIcon.movedKey),
                                hinted: d.bool(forKey: MenuBarIcon.hintedKey)) {
        case .nothing: break
        case .reset:
            d.removeObject(forKey: MenuBarIcon.movedKey)
            d.removeObject(forKey: MenuBarIcon.hintedKey)
        case .moveRight:
            d.set(true, forKey: MenuBarIcon.movedKey)
            RecorderLog.write("menu bar icon hidden: moving it to the right edge")
            moveIconRight()
            mainAfter(3) { [weak self] in self?.checkIconVisible() }
        case .hint:
            d.set(true, forKey: MenuBarIcon.hintedKey)
            RecorderLog.write("menu bar icon still hidden at the right edge")
            onIconHidden()
        }
    }

    /// macOS reads an item's place when the item is made: drop it, set the place, make it again.
    private func moveIconRight() {
        let name = item.autosaveName ?? "Item-0"
        NSStatusBar.system.removeStatusItem(item)
        UserDefaults.standard.set(MenuBarIcon.rightmost, forKey: MenuBarIcon.positionKey(name))
        item = NSStatusBar.system.statusItem(withLength: NSStatusItem.variableLength)
        item.autosaveName = name
        item.menu = menu
        stateChanged()
    }

    private var defaultsObserver: NSObjectProtocol?
    /// The quiet-icon flag the icon was last drawn with.
    private var quietIcon = UserDefaults.standard.bool(forKey: QuietIcon.defaultsKey)

    var button: NSStatusBarButton? { item.button }

    /// State changed: icon and tooltip. The menu itself is rebuilt when opened.
    func stateChanged() {
        let s = snapshot()
        quietIcon = UserDefaults.standard.bool(forKey: QuietIcon.defaultsKey)
        // Icon only, no timer: macOS hides wide items under the camera notch.
        if s.recording.isRecording {
            item.button?.image = quietIcon
                ? symbol("record.circle")
                : symbol("record.circle.fill", .systemRed)
        } else if s.processing {
            item.button?.image = symbol("waveform.badge.magnifyingglass") ?? symbol("hourglass")
        } else {
            item.button?.image = symbol("waveform")
        }
        tick()
    }

    /// Once a second while recording: the tooltip and the status line of the open menu.
    func tick() {
        let s = snapshot()
        let elapsed = s.recording.session?.elapsed() ?? ""
        item.button?.toolTip = s.recording.isRecording ? L("Sozvon: идёт запись %@", elapsed) : "Sozvon"
        header?.title = "Sozvon · " + status(s)
    }

    private func status(_ s: MenuSnapshot) -> String {
        if s.engineUpdating { return L("Обновляю движок…") }
        if s.recording.isRecording { return L("Идёт запись %@", s.recording.session?.elapsed() ?? "") }
        if s.recording.isStarting { return L("Начинаю запись…") }
        if s.recording.isStopping { return L("Сохраняю запись…") }
        if !s.setupDone || !s.engine.isUsable { return L("Нужна настройка") }
        if s.processing { return s.estimate.map { L("Расшифровка…") + " " + $0 } ?? L("Расшифровка…") }
        return L("Готов к записи")
    }

    func menuNeedsUpdate(_ menu: NSMenu) {
        rebuild()
    }

    private func rebuild() {
        let s = snapshot()
        menu.removeAllItems()
        func add(_ title: String, _ sym: String? = nil, key: String = "", tint: NSColor? = nil, on: Bool? = nil,
                 _ handler: @escaping () -> Void) {
            let i = ActionMenuItem(title, key: key, handler: handler)
            if let sym, var img = NSImage(systemSymbolName: sym, accessibilityDescription: title) {
                if let tint { img = img.withSymbolConfiguration(.init(paletteColors: [tint])) ?? img }
                i.image = img
            }
            if let on { i.state = on ? .on : .off }
            menu.addItem(i)
        }
        // Header with status, like the system Control Center menus.
        let h = NSMenuItem.sectionHeader(title: "Sozvon · " + status(s))
        menu.addItem(h)
        header = h
        if let update = s.update {
            add(s.updateReady ? L("Перезапустить и обновить до %@", update) : L("Доступна версия %@…", update),
                s.updateReady ? "arrow.clockwise.circle.fill" : "arrow.down.circle.fill", tint: .systemBlue, actions.openUpdate)
            menu.addItem(.separator())
        }
        if !s.setupDone && !s.recording.isCapturing {
            add(L("Завершить настройку…"), "arrow.down.circle.dotted", actions.showSetup)
            menu.addItem(.separator())
            add(L("Выйти из Sozvon"), "rectangle.portrait.and.arrow.right", key: "q", actions.quit)
            return
        }
        if s.recording.isRecording {
            // Stop is always available, even if the engine "went missing" (model changed mid-recording).
            add(L("Остановить и расшифровать"), "stop.circle.fill", key: "r", tint: .systemRed, actions.toggleRecording)
            add(L("Отметить важное"), "star", actions.mark)
            if let i = menu.items.last {
                // Shown as ⌃⌥I: the shortcut itself is global (HotKey), the menu only displays it.
                i.keyEquivalent = "i"
                i.keyEquivalentModifierMask = [.control, .option]
            }
            add(L("Проект и собеседники…"), "person.2.badge.plus", actions.editInfo)
        } else if !s.engine.isUsable {
            add(L("Завершить настройку…"), "arrow.down.circle.dotted", actions.showSetup)
        } else if !s.recording.isCapturing && !s.recording.isStarting {
            add(L("Начать запись"), "record.circle", key: "r", tint: .systemRed, actions.toggleRecording)
        }
        menu.addItem(.separator())
        // Not while recording: the prompt window is busy with "Project and Participants".
        if s.pendingInfo > 0 && !s.recording.isCapturing && !s.recording.isStarting {
            add(L("Ждут описания: %@", s.pendingInfo), "text.bubble", actions.describePending)
        }
        if let q = s.queueEstimate {
            let i = NSMenuItem(title: L("Очередь: %@", q), action: nil, keyEquivalent: "")
            i.isEnabled = false
            menu.addItem(i)
        }
        if s.hasLastTranscript { add(L("Последняя расшифровка"), "doc.text.magnifyingglass", actions.openLast) }
        if s.canRedoLast { add(L("Расшифровать заново…"), "arrow.counterclockwise", actions.redoLast) }
        add(L("Звонки…"), "list.bullet.rectangle", key: "l", actions.showCalls)
        add(L("Проекты…"), "folder.badge.person.crop", actions.showProjects)
        menu.addItem(.separator())
        add(L("Плавающая панель"), "pip", on: s.panelEnabled, actions.togglePanel)
        add(L("Открывать при входе"), "power", on: SMAppService.mainApp.status == .enabled) {
            let a = SMAppService.mainApp
            if a.status == .enabled { try? a.unregister() } else { try? a.register() }
        }
        // Settings and Quit together, below the toggles (Capsule design, status menu).
        menu.addItem(.separator())
        add(L("Настройки…"), "gearshape", key: ",", actions.showSettings)
        add(L("Выйти из Sozvon"), "rectangle.portrait.and.arrow.right", key: "q", actions.quit)
    }

    private func symbol(_ name: String, _ color: NSColor? = nil) -> NSImage? {
        let cfg = NSImage.SymbolConfiguration(pointSize: 14, weight: .medium)
        var img = NSImage(systemSymbolName: name, accessibilityDescription: "Sozvon")?.withSymbolConfiguration(cfg)
        if let color {
            img = img?.withSymbolConfiguration(NSImage.SymbolConfiguration(paletteColors: [color]))
            img?.isTemplate = false
        } else {
            img?.isTemplate = true
        }
        return img
    }

    /// Main menu (visible while a window is open): without Edit, ⌘C/⌘V/⌘Z don't work in text fields.
    static func installMainMenu(settings: @escaping () -> Void, calls: @escaping () -> Void, quit: @escaping () -> Void) {
        let main = NSMenu()
        func sub(_ title: String, _ items: [NSMenuItem]) {
            let item = NSMenuItem(title: title, action: nil, keyEquivalent: "")
            let m = NSMenu(title: title)
            items.forEach(m.addItem)
            item.submenu = m
            main.addItem(item)
        }
        func it(_ t: String, _ a: Selector?, _ k: String, _ mods: NSEvent.ModifierFlags = .command) -> NSMenuItem {
            let i = NSMenuItem(title: t, action: a, keyEquivalent: k)
            i.keyEquivalentModifierMask = mods
            return i
        }
        sub("Sozvon", [
            it(L("О программе Sozvon"), #selector(NSApplication.orderFrontStandardAboutPanel(_:)), ""),
            .separator(),
            ActionMenuItem(L("Настройки…"), key: ",", handler: settings),
            ActionMenuItem(L("Звонки…"), key: "l", handler: calls),
            .separator(),
            it(L("Скрыть Sozvon"), #selector(NSApplication.hide(_:)), "h"),
            ActionMenuItem(L("Выйти из Sozvon"), key: "q", handler: quit),
        ])
        sub(L("Правка"), [
            it(L("Отменить"), Selector(("undo:")), "z"),
            it(L("Повторить"), Selector(("redo:")), "z", [.command, .shift]),
            .separator(),
            it(L("Вырезать"), #selector(NSText.cut(_:)), "x"),
            it(L("Копировать"), #selector(NSText.copy(_:)), "c"),
            it(L("Вставить"), #selector(NSText.paste(_:)), "v"),
            it(L("Выбрать все"), #selector(NSText.selectAll(_:)), "a"),
        ])
        sub(L("Окно"), [
            it(L("Свернуть"), #selector(NSWindow.performMiniaturize(_:)), "m"),
            it(L("Закрыть"), #selector(NSWindow.performClose(_:)), "w"),
        ])
        NSApp.mainMenu = main
    }
}
