# Device presence and local notifications

## Reading a snapshot

The default SetupAPI scan uses DIGCF_ALLCLASSES | DIGCF_PRESENT. The other local views use DIGCF_ALLCLASSES alone. Absence means Windows retained a device registration and reported that node as not present. Windows can discard registrations. This list cannot reconstruct every historical attachment.

Use the presence button (Ctrl+Shift+P) or the additional actions menu to switch between present, not present, all registered and unknown presence. Choosing a broader local scope can require a scan. Imported reports filter their own rows without consulting this computer. The three counters cover the loaded snapshot. The shown count reflects the current search and filters. Grouping respects presence. The tree separates parent links across presence states. Inspect a row's technical details for the raw status and the evidence source.

Presence and Configuration Manager status answer different questions. A disabled device (code 22) may be present. A missing driver (28) on an absent registration stays in the raw problem fields but does not increment actionable totals. A device lost during reading is marked separately and presence becomes unknown. Neither code 45 nor an unsuccessful Windows call establishes absence.

## Evidence

- [SetupDiGetClassDevsW](https://learn.microsoft.com/en-us/windows/win32/api/setupapi/nf-setupapi-setupdigetclassdevsw) selects the population. Both modes use the same cancellable scanner.
- DEVPKEY_Device_IsPresent in the [Windows SDK](https://github.com/microsoft/win32metadata/blob/main/generation/WinSDK/RecompiledIdlHeaders/shared/devpkey.h) uses format ID 540B947E-8B40-45BC-A8A2-6A0B894CBDA2, PID 5. DEVPROP_TYPE_BOOLEAN (0x11) accepts one byte, 0xFF or 0x00. See [devpropdef.h](https://github.com/microsoft/win32metadata/blob/main/generation/WinSDK/RecompiledIdlHeaders/shared/devpropdef.h).
- With no usable property, present-set membership supplies positive evidence unless a removal was observed. In registered mode a successful [CM_Locate_DevNodeW](https://learn.microsoft.com/en-us/windows/win32/api/cfgmgr32/nf-cfgmgr32-cm_locate_devnodew) with CM_LOCATE_DEVNODE_NORMAL corroborates presence. Failed fallback leaves unknown and records the issue. No phantom node is created.

## Event handling

The GUI requests [CM_Register_Notification](https://learn.microsoft.com/en-us/windows/win32/api/cfgmgr32/nf-cfgmgr32-cm_register_notification) for [all device instances](https://learn.microsoft.com/en-us/windows/win32/api/cfgmgr32/ns-cfgmgr32-cm_notify_filter). The callback records enumeration, start or node removal and posts a coalesced wake-up. Registration failure leaves manual scans available. [Unregistration](https://learn.microsoft.com/en-us/windows/win32/api/cfgmgr32/nf-cfgmgr32-cm_unregister_notification) runs outside the callback. DriverScout does not poll, restart devices or run a background service.

The latest successful snapshot keeps its scan time. An event increments a generation even while scanning. Only a successful scan that covers that generation can clear the change warning. A failed scan retains earlier data and error details. Imported snapshots keep the reported freshness independently of local events.

Ctrl+J opens the local journal. The connection toolbar exposes automatic refresh and PnP events. These local actions are disabled while viewing a report. Automatic refresh starts off. When enabled it waits for 1.5 seconds of quiet. One scan can run at a time. Three consecutive automatic attempts without a quiet break pause the loop. A manual scan or a new signal after a ten-second break outside a scan resets the cap. A failure alone never schedules another attempt.

The event window shows a point-in-time view of the last 200 batches or confirmations in memory. Open it again to refresh. Adjacent notifications of one kind can coalesce. They carry no copied instance IDs. Confirmations require two complete local registered scans with unique matching instance IDs and opposite known presence. A PnP start or removal can also follow software reconfiguration. No physical cable change is inferred. The journal is neither persisted nor included in reports. Names can still identify people in screenshots.

## Validation

Windows 11 x64, standard account. 240 present and 90 non-present registrations. All 90 absent instance IDs matched a read-only PnPUtil disconnected enumeration. Registration and teardown exercised on Windows. The RU dark and EN light WinForms smoke tests switched table/tree, changed coverage and injected a burst through the session input. Refresh preserved selection and filter.

The owner confirmed physical USB connection and disconnection and tested moving the window between monitors with different DPI settings in Portable v0.1.7 (b544403). The checklist below describes further steps. Individual journal entries and refresh timings were not reported by the owner.

## Manual USB acceptance

With automatic refresh off, scan registered devices and note a spare USB mouse. Unplug it physically, check the stale indicator, refresh and inspect Ctrl+J. Reconnect and refresh again. Check for opposite known states on an unambiguous device. Repeat with automatic refresh enabled and check that a burst settles before a single scan. Turn it off afterwards. Open a report and confirm local changes cannot refresh its contents. Record notification availability and any unknown states.
