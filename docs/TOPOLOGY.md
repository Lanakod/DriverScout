# Devices by connection

Choose All devices and clear search to see the entire available snapshot. Use the table/tree button or Ctrl+T. The additional actions menu still offers Devices by connection. When space runs out, use the toolbar overflow or keyboard. Arrow keys navigate and expand branches. Enter toggles a branch or loads the next page. Alt+Up selects the recorded parent. Ctrl+F focuses search, Enter selects the result pane. A temporary filter can hide a selected device. Clearing it restores the prior selection if it still exists and no new row was chosen. A rescan restores only an unambiguous instance match. Earlier report numbers have no authority in a new scan. Toggle back to restore the table. Grouping and multi-selection apply to the table.

The filter counts matching devices only. Context nodes show the ancestors needed to reach matches. Branch counts include the current node and all recorded descendants with a problem, missing driver or disabled state, including hidden rows. A partial report can undercount problems. The number beside each name is local to this view.

Windows exposes a logical PnP hierarchy. An unknown parent is not evidence that a device is a physical root. Missing parents may be outside the scan or report. Shared containers and repeated hardware IDs never establish parentage. Software devices and virtual buses can appear anywhere Windows reports them. The tree cannot establish motherboard wiring, external connector labels, PCIe lane counts, link rates or USB bandwidth.

## Windows properties

The existing present-device scan reads [device relations](https://learn.microsoft.com/en-us/windows-hardware/drivers/install/retrieving-device-relations) through SetupDiGetDevicePropertyW. See [SDK devpkey.h](https://github.com/microsoft/win32metadata/blob/main/generation/WinSDK/RecompiledIdlHeaders/shared/devpkey.h), [Parent](https://learn.microsoft.com/en-us/windows-hardware/drivers/install/devpkey-device-parent) and [LocationPaths](https://learn.microsoft.com/en-us/windows-hardware/drivers/install/devpkey-device-locationpaths). The modern property model is available from Vista. Individual properties depend on the enumerator, driver and Windows version.

|DEVPKEY_Device suffix|Property set GUID|PID|DEVPROP_TYPE|
|---|---|---:|---|
|Parent|4340A6C5-93FA-4706-972C-7B648008A5A7|8|STRING|
|ContainerId|8C7ED206-3F8A-4827-B3AB-AE9E1FAEFC6C|2|GUID|
|LocationPaths|A45C254E-DF1C-4EFD-8020-67D146A850E0|37|STRING_LIST|
|LocationInfo|same device set|15|STRING|
|EnumeratorName|same device set|24|STRING|
|BusTypeGuid|same device set|21|GUID|
|BusNumber|same device set|23|UINT32|
|Address|same device set|30|UINT32|
|RemovalPolicy|same device set|33|UINT32|

Some Learn tables label the last three fields INT32. The reader follows the SDK UINT32 definitions and preserves raw bits. Addresses are bus-specific. Paths remain literal. Missing, inaccessible and ill-typed values use the existing property issue channel. No DEVINST survives the scan.

## Local validation

Windows 11 x64, standard user, 240 present devices. Compared three links each for USB, PCI, HID and SWD against Get-PnpDeviceProperty. All twelve matched. Device Manager's visual tree was inaccessible to UI automation. Default JSON reopened with 239 links. Real WinForms controls were exercised in RU/dark and EN/light.

Single synthetic Release samples with one wide branch and its final device selected. Index / total including display and message pump in ms: 100 nodes 4.83 / 31, 1000 nodes 0.55 / 10, 5000 nodes 7.26 / 25, 10000 nodes 13.01 / 32. The first run includes initialization. Only 83 tree items were materialized in each case.
