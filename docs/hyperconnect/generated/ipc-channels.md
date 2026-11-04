# HyperConnect 2.0.3.566 — Electron IPC 通道清单（自动生成）

> 来源：旧批次 `_re/HyperConnect/2.0.3.566/07-data/ipc-channels-all.json`（从 `app.asar` 的 main/preload/renderer 产物正则提取）。
> **2026-11-04 重建未包含该 JSON**（`extract_ipc.js` / `merge_ipc.js` 不在现有工具集），下表为旧批次数据，待验证。
> 总计 647 条、139 个命名空间。其中一部分是正则噪声（CSS/URL/XML 片段），真实 IPC 集中在 interconnect / account / notification / fileTransfer* / remoteControl 等命名空间。

| 命名空间 | 条数 |
| --- | ---: |
| `interconnect` | 64 |
| `remoteControl` | 35 |
| `fileRecords` | 22 |
| `account` | 21 |
| `node` | 21 |
| `scheduledTask` | 19 |
| `labs` | 15 |
| `notification` | 13 |
| `GroupChatHook` | 12 |
| `accountLoginWindow` | 10 |
| `mcp` | 10 |
| `shell` | 10 |
| `window` | 10 |
| `dialog` | 9 |
| `xiaoaihost` | 8 |
| `xiaoai` | 8 |
| `skills` | 8 |
| `offline-model` | 8 |
| `ms-settings` | 8 |
| `fileDownload` | 8 |
| `ota` | 8 |
| `appInfo` | 7 |
| `miclaw` | 7 |
| `oauth` | 7 |
| `passport-jsb` | 7 |
| `permissions` | 7 |
| `persist` | 7 |
| `screenshot-overlay` | 7 |
| `superXiaoAiWindow` | 7 |
| `supportFile` | 6 |
| `zip` | 6 |
| `sync` | 6 |
| `mitalk` | 6 |
| `eventSensor` | 6 |
| `agent` | 6 |
| `adaptiveNotification` | 6 |
| `groupTask` | 6 |
| `xiaomihome` | 5 |
| `recording` | 5 |
| `otelViewer` | 5 |
| `fileInfoWindow` | 5 |
| `i18n` | 5 |
| `commercialization` | 5 |
| `backgroundTask` | 5 |
| `awareness` | 5 |
| `devices` | 5 |
| `job` | 4 |
| `user` | 4 |
| `miservice` | 4 |
| `log` | 4 |
| `fileTransferSend` | 4 |
| `appUpdate` | 4 |
| `enterprise-mcp` | 4 |
| `agentCard` | 4 |
| `adaptiveNotificationLab` | 4 |
| `fileTransfer` | 4 |
| `startup` | 3 |
| `store` | 3 |
| `skills_manage` | 3 |
| `system-thumbnail` | 3 |
| `xml` | 3 |
| `superXiaoAi` | 3 |
| `retry` | 3 |
| `video-thumbnail` | 3 |
| `meetingWindow` | 3 |
| `mcp_manage` | 3 |
| `diag` | 3 |
| `devicePersona` | 3 |
| `data-migration` | 3 |
| `permission` | 3 |
| `Bash` | 3 |
| `task` | 2 |
| `request` | 2 |
| `persisted_route` | 2 |
| `native` | 2 |
| `meetingPopup` | 2 |
| `local_file_search` | 2 |
| `llm` | 2 |
| `fileTransferIconPopover` | 2 |
| `transport` | 2 |
| `disabled` | 2 |
| `deviceChat` | 2 |
| `connect` | 2 |
| `api` | 2 |
| `analytics` | 2 |
| `MaterialDownloadFailed` | 2 |
| `DownloadFailed` | 2 |
| `A1` | 2 |
| `feedback` | 2 |
| `react-compiler-stub` | 1 |
| `query` | 1 |
| `privacy` | 1 |
| `org` | 1 |
| `ms-office-suite` | 1 |
| `offlineModel` | 1 |
| `network` | 1 |
| `xiaomiAccount` | 1 |
| `mock-file-transfer-device` | 1 |
| `onboarding` | 1 |
| `resolve-data-url-asset` | 1 |
| `serviceToken` | 1 |
| `runWithAgent` | 1 |
| `scheduled-task` | 1 |
| `session` | 1 |
| `sessionFocus` | 1 |
| `toggle` | 1 |
| `transfer_file` | 1 |
| `vite` | 1 |
| `webview` | 1 |
| `xiaoai-disabled-stub` | 1 |
| `memory` | 1 |
| `retried` | 1 |
| `market` | 1 |
| `env` | 1 |
| `live` | 1 |
| `xlink` | 1 |
| `GroupTaskApi` | 1 |
| `TelemetrySafeError` | 1 |
| `WebviewRouter` | 1 |
| `a2a` | 1 |
| `auto-launch-disabled` | 1 |
| `bundled` | 1 |
| `card` | 1 |
| `cloudSandbox` | 1 |
| `disconnect` | 1 |
| `main-window` | 1 |
| `display` | 1 |
| `drag` | 1 |
| `error` | 1 |
| `event` | 1 |
| `external-provider` | 1 |
| `fileRecord` | 1 |
| `file_discovery` | 1 |
| `files` | 1 |
| `focus-visible` | 1 |
| `installed` | 1 |
| `ipc` | 1 |
| `domain` | 1 |
| `xmlns` | 1 |

## 明细

### A1

- `A1:T200`
- `A1:T201`

### a2a

- `a2a:p2pFileReceived`

### account

- `account:getBusinessServiceToken`
- `account:getInfo`
- `account:getPrivacyWithdrawalStatus`
- `account:getProfile`
- `account:getStatus`
- `account:getUserInfo`
- `account:getXiaomiUserId`
- `account:initialize`
- `account:login`
- `account:logout`
- `account:logoutFromNative`
- `account:openPassportPage`
- `account:privacyWithdraw`
- `account:privacyWithdrawalStatusChanged`
- `account:refreshAfterNetworkRecovery`
- `account:refreshServiceToken`
- `account:requireLogin`
- `account:showLogin`
- `account:statusChanged`
- `account:superXiaoAiPrivacyAuthorize`
- `account:superXiaoAiPrivacyStatusChanged`

### accountLoginWindow

- `accountLoginWindow:cancelled`
- `accountLoginWindow:close`
- `accountLoginWindow:hideVerify`
- `accountLoginWindow:minimize`
- `accountLoginWindow:notifySuccess`
- `accountLoginWindow:open`
- `accountLoginWindow:registerDone`
- `accountLoginWindow:showVerify`
- `accountLoginWindow:success`
- `accountLoginWindow:webLoginSuccess`

### adaptiveNotification

- `adaptiveNotification:close`
- `adaptiveNotification:height`
- `adaptiveNotification:hide`
- `adaptiveNotification:hover`
- `adaptiveNotification:ready`
- `adaptiveNotification:render`

### adaptiveNotificationLab

- `adaptiveNotificationLab:open`
- `adaptiveNotificationLab:setRule`
- `adaptiveNotificationLab:show`
- `adaptiveNotificationLab:updateProgress`

### agent

- `agent:builtin`
- `agent:custom`
- `agent:default`
- `agent:error`
- `agent:focus-input`
- `agent:session-started`

### agentCard

- `agentCard:getLocal`
- `agentCard:getRemote`
- `agentCard:setLocal`
- `agentCard:validate`

### analytics

- `analytics:getDebugState`
- `analytics:track`

### api

- `api:fetch`
- `api:stream`

### appInfo

- `appInfo:getAutoLaunch`
- `appInfo:getBuildNumber`
- `appInfo:getSystemLocale`
- `appInfo:getVersion`
- `appInfo:getVersionInfo`
- `appInfo:openUserDataFolder`
- `appInfo:setAutoLaunch`

### appUpdate

- `appUpdate:cancelDownload`
- `appUpdate:download`
- `appUpdate:downloadProgress`
- `appUpdate:install`

### auto-launch-disabled

- `auto-launch-disabled:env`

### awareness

- `awareness:activate`
- `awareness:deactivate`
- `awareness:invoke`
- `awareness:reply`
- `awareness:request`

### backgroundTask

- `backgroundTask:cancel`
- `backgroundTask:completed`
- `backgroundTask:groupUpdate`
- `backgroundTask:list`
- `backgroundTask:statusUpdate`

### Bash

- `Bash:rm`
- `Bash:rmdir`
- `Bash:sudo`

### bundled

- `bundled:resources/mingit`

### card

- `card:executeAction`

### cloudSandbox

- `cloudSandbox:artifactsReady`

### commercialization

- `commercialization:featureBlocked`
- `commercialization:getQuota`
- `commercialization:quotaChanged`
- `commercialization:refreshQuota`
- `commercialization:subscribe`

### connect

- `connect:failed`
- `connect:start`

### data-migration

- `data-migration:exit-confirm`
- `data-migration:show-exit-confirm`
- `data-migration:status`

### deviceChat

- `deviceChat:messageReceived`
- `deviceChat:send`

### devicePersona

- `devicePersona:getLocal`
- `devicePersona:setLocal`
- `devicePersona:validate`

### devices

- `devices:getCachedDevices`
- `devices:getLocalDeviceId`
- `devices:listUnified`
- `devices:presenceChange`
- `devices:sendToDevice`

### diag

- `diag:ping`
- `diag:pong`
- `diag:report`

### dialog

- `dialog:authorizeFilePaths`
- `dialog:captureScreen`
- `dialog:compressImageDataUrl`
- `dialog:listFixedDrives`
- `dialog:readFileAsDataUrl`
- `dialog:saveInlineFile`
- `dialog:selectDirectory`
- `dialog:selectFile`
- `dialog:selectFiles`

### disabled

- `disabled:cursor-not-allowed`
- `disabled:opacity-45`

### disconnect

- `disconnect:failed`

### display

- `display:none`

### domain

- `domain:hostname`

### DownloadFailed

- `DownloadFailed:InvalidSignedUrl`
- `DownloadFailed:NoAvailableCandidate`

### drag

- `drag:startDrag`

### enterprise-mcp

- `enterprise-mcp:discover`
- `enterprise-mcp:getState`
- `enterprise-mcp:setProviderEnabled`
- `enterprise-mcp:stateChanged`

### env

- `env:MICLAW_GIT_BASH_PATH`

### error

- `error:immediate`

### event

- `event:recentAppsChanged`

### eventSensor

- `eventSensor:addRule`
- `eventSensor:disableByEventKind`
- `eventSensor:disableRule`
- `eventSensor:enableByEventKind`
- `eventSensor:enableRule`
- `eventSensor:getRules`

### external-provider

- `external-provider:XiaomiPCManager`

### feedback

- `feedback:getTypeList`
- `feedback:submit`

### file_discovery

- `file_discovery:turn_file_selection_result_sets`

### fileDownload

- `fileDownload:batchProgress`
- `fileDownload:batchSave`
- `fileDownload:cancel`
- `fileDownload:complete`
- `fileDownload:request`
- `fileDownload:resolvePaths`
- `fileDownload:toCache`
- `fileDownload:toDefault`

### fileInfoWindow

- `fileInfoWindow:close`
- `fileInfoWindow:getInitData`
- `fileInfoWindow:init`
- `fileInfoWindow:open`
- `fileInfoWindow:ready`

### fileRecord

- `fileRecord:scrollToMessage`

### fileRecords

- `fileRecords:added`
- `fileRecords:batchDelete`
- `fileRecords:checkFileExists`
- `fileRecords:cleanupExpired`
- `fileRecords:deleteLocalCopy`
- `fileRecords:downloadCloudFile`
- `fileRecords:get`
- `fileRecords:getCloudJumpTarget`
- `fileRecords:list`
- `fileRecords:markDeleted`
- `fileRecords:markFileDeletedLocally`
- `fileRecords:recordAdded`
- `fileRecords:recordUpdated`
- `fileRecords:refreshThumbnailUrl`
- `fileRecords:saveToLocal`
- `fileRecords:sendToDevice`
- `fileRecords:syncCloudFiles`
- `fileRecords:updateCloudStatus`
- `fileRecords:updateDownloadState`
- `fileRecords:updateLifecycleState`
- `fileRecords:updateStatus`
- `fileRecords:updated`

### files

- `files:registered`

### fileTransfer

- `fileTransfer:failed`
- `fileTransfer:notify`
- `fileTransfer:uploaded`
- `fileTransfer:uploading`

### fileTransferIconPopover

- `fileTransferIconPopover:getSendContext`
- `fileTransferIconPopover:setSendContext`

### fileTransferSend

- `fileTransferSend:close`
- `fileTransferSend:open`
- `fileTransferSend:payload`
- `fileTransferSend:ready`

### focus-visible

- `focus-visible:border-primary`

### GroupChatHook

- `GroupChatHook:deviceChatTimeoutWarn`
- `GroupChatHook:filter`
- `GroupChatHook:intentRelayTone`
- `GroupChatHook:merge`
- `GroupChatHook:onGroupChatBubbleSync`
- `GroupChatHook:progressMessage`
- `GroupChatHook:resolveAccountAllSessionId`
- `GroupChatHook:resultTone`
- `GroupChatHook:subtaskComplete`
- `GroupChatHook:timeoutWarn`
- `GroupChatHook:workerRemoteMessage`
- `GroupChatHook:writeLocal`

### groupTask

- `groupTask:cancel`
- `groupTask:fileTransferActivity`
- `groupTask:simulateEvent`
- `groupTask:start`
- `groupTask:subtaskUpdate`
- `groupTask:taskReceived`

### GroupTaskApi

- `GroupTaskApi:cancel`

### i18n

- `i18n:getCurrentLanguage`
- `i18n:getLanguagePreference`
- `i18n:languageApplied`
- `i18n:languageChanged`
- `i18n:setLanguagePreference`

### installed

- `installed:common-paths`

### interconnect

- `interconnect:acceptPrivacyConsent`
- `interconnect:activateSharedDesktop`
- `interconnect:activateXiaomiPcManager`
- `interconnect:cancelAddDeviceQr`
- `interconnect:cancelFileTransfer`
- `interconnect:cancelReceiveTransfer`
- `interconnect:cancelTransfer`
- `interconnect:checkAppIsValid`
- `interconnect:checkUpdate`
- `interconnect:disconnectHotspot`
- `interconnect:disconnectRecentApp`
- `interconnect:disconnectSharedDesktop`
- `interconnect:emitAccountChanged`
- `interconnect:emitFileTransferMock`
- `interconnect:enableHotspotAutoConnect`
- `interconnect:eventListenersReady`
- `interconnect:forceSetFeatureSetting`
- `interconnect:getAccountStatus`
- `interconnect:getCachedDeviceSnapshot`
- `interconnect:getFeatureSettings`
- `interconnect:getFileTransferStatus`
- `interconnect:getHotspotAutoConnectEligibility`
- `interconnect:getLocationAuthorizationStatus`
- `interconnect:getNativeRuntimeStatus`
- `interconnect:getNetworkStatus`
- `interconnect:getPlatformStatus`
- `interconnect:getPrivateNetworkStatus`
- `interconnect:getRecentApps`
- `interconnect:getSharedDesktopFocus`
- `interconnect:getSharedDesktopStatus`
- `interconnect:isFeatureDisabled`
- `interconnect:isReady`
- `interconnect:isXiaomiPcManagerInstalled`
- `interconnect:listDevices`
- `interconnect:listFileTransferDevices`
- `interconnect:login`
- `interconnect:logout`
- `interconnect:openFileTransfer`
- `interconnect:openNativePanel`
- `interconnect:openRecentApp`
- `interconnect:openSharedDesktop`
- `interconnect:pcManagerConflictChanged`
- `interconnect:refreshFileTransferDiscovery`
- `interconnect:removeCachedDevice`
- `interconnect:removeDevice`
- `interconnect:requestAddDeviceQr`
- `interconnect:requestHotspot`
- `interconnect:requestLocationPermission`
- `interconnect:resetScreenExtensionSidebarPosition`
- `interconnect:respondToHotspotConfirm`
- `interconnect:respondToTransfer`
- `interconnect:restartAfterXiaomiPcManagerUninstall`
- `interconnect:ringDevice`
- `interconnect:sendFileListConfirmed`
- `interconnect:sendFileTransfer`
- `interconnect:sendNavigationCommand`
- `interconnect:setFeatureSetting`
- `interconnect:setPermissionModalVisible`
- `interconnect:showRingConfirmDialog`
- `interconnect:stopRing`
- `interconnect:submitFeedback`
- `interconnect:switchDevice`
- `interconnect:updateScreenExtensionSidebarPosition`
- `interconnect:withdrawPrivacyConsent`

### ipc

- `ipc:readOverflow`

### job

- `job:done`
- `job:enqueue`
- `job:finish`
- `job:start`

### labs

- `labs:getCloudSandboxPreLevel`
- `labs:getMemoryPlaintextState`
- `labs:getOtaOneShotForceUpdate`
- `labs:getOtlpConfig`
- `labs:loadTraceSession`
- `labs:openOtlpDir`
- `labs:openOtlpViewer`
- `labs:setCloudSandboxPreLevel`
- `labs:setLlmLogging`
- `labs:setMemoryPlaintext`
- `labs:setOtaOneShotForceUpdate`
- `labs:setOtlpConfig`
- `labs:setRemoteControl`
- `labs:setVerboseLogging`
- `labs:showCallTrace`

### live

- `live:dvr`

### llm

- `llm:attempt_end`
- `llm:attempt_start`

### local_file_search

- `local_file_search:recent_empty_keyword_searches`
- `local_file_search:turn_search_executions`

### log

- `log:exportZip`
- `log:getPath`
- `log:openFolder`
- `log:renderer`

### main-window

- `main-window:visibility-changed`

### market

- `market:code`

### MaterialDownloadFailed

- `MaterialDownloadFailed:NoCandidate`
- `MaterialDownloadFailed:NoRelayUrl`

### mcp

- `mcp:connectionStatusChanged`
- `mcp:create`
- `mcp:delete`
- `mcp:fetchMarketplace`
- `mcp:getConnectionStatus`
- `mcp:list`
- `mcp:refreshConnections`
- `mcp:serversChanged`
- `mcp:setEnabled`
- `mcp:update`

### mcp_manage

- `mcp_manage:delete`
- `mcp_manage:list`
- `mcp_manage:refresh`

### meetingPopup

- `meetingPopup:close`
- `meetingPopup:open`

### meetingWindow

- `meetingWindow:close`
- `meetingWindow:data`
- `meetingWindow:open`

### memory

- `memory:getBootstrapStatus`

### miclaw

- `miclaw:check-service-status`
- `miclaw:incomplete-stream`
- `miclaw:noteScrollTo`
- `miclaw:pendingScreenshotCaptured`
- `miclaw:repair-aiservice`
- `miclaw:service-state-changed`
- `miclaw:transient-cross-device`

### miservice

- `miservice:getStatus`
- `miservice:login_rsp`
- `miservice:repair`
- `miservice:statusChanged`

### mitalk

- `mitalk:delDevice`
- `mitalk:deviceListUpdated`
- `mitalk:deviceMessage`
- `mitalk:getCachedDevices`
- `mitalk:getLocalDeviceId`
- `mitalk:listDevices`

### mock-file-transfer-device

- `mock-file-transfer-device:0`

### ms-office-suite

- `ms-office-suite:pdf`

### ms-settings

- `ms-settings:bluetooth`
- `ms-settings:display`
- `ms-settings:network`
- `ms-settings:network-wifi`
- `ms-settings:notifications`
- `ms-settings:privacy-location`
- `ms-settings:privacy-microphone`
- `ms-settings:privacy-radios`

### native

- `native:isReady-threw`
- `native:not-ready`

### network

- `network:status-change`

### node

- `node:async_hooks`
- `node:buffer`
- `node:child_process`
- `node:crypto`
- `node:events`
- `node:fs`
- `node:fs/promises`
- `node:module`
- `node:net`
- `node:os`
- `node:path`
- `node:perf_hooks`
- `node:process`
- `node:readline`
- `node:stream`
- `node:stream/promises`
- `node:tls`
- `node:url`
- `node:util`
- `node:worker_threads`
- `node:zlib`

### notification

- `notification:action`
- `notification:checkPermission`
- `notification:getPermissionStatus`
- `notification:getPhoneNotifSyncChipVisible`
- `notification:getPhoneNotifSyncTarget`
- `notification:getPhoneNotifSyncTargets`
- `notification:getPreferences`
- `notification:openSystemSettings`
- `notification:permissionRecovered`
- `notification:permissionWarning`
- `notification:resetPermissionCache`
- `notification:sendTest`
- `notification:setPreferences`

### oauth

- `oauth:authorize`
- `oauth:cancelAuthorize`
- `oauth:discover`
- `oauth:getState`
- `oauth:refresh`
- `oauth:revoke`
- `oauth:stateChanged`

### offline-model

- `offline-model:clear-sleep-state`
- `offline-model:clearSleepPauseTriggered`
- `offline-model:download-status`
- `offline-model:exit-confirm`
- `offline-model:getSleepPauseTriggered`
- `offline-model:log`
- `offline-model:show-exit-confirm`
- `offline-model:system-suspend`

### offlineModel

- `offlineModel:sleepPauseTriggered`

### onboarding

- `onboarding:getDebugOverride`

### org

- `org:create_api_key`

### ota

- `ota:cancel`
- `ota:check`
- `ota:download`
- `ota:install`
- `ota:is-dev-mode`
- `ota:progress`
- `ota:state-changed`
- `ota:status`

### otelViewer

- `otelViewer:listDefaultFiles`
- `otelViewer:loadDefault`
- `otelViewer:openCallTrace`
- `otelViewer:pickFiles`
- `otelViewer:readDefaultFiles`

### passport-jsb

- `passport-jsb:closePage`
- `passport-jsb:getConfig`
- `passport-jsb:getDeviceInfo`
- `passport-jsb:getSystemInfo`
- `passport-jsb:invoke`
- `passport-jsb:showDialog`
- `passport-jsb:showToast`

### permission

- `permission:clearAllAlwaysAllowed`
- `permission:listAlwaysAllowed`
- `permission:revokeAlwaysAllowed`

### permissions

- `permissions:checkCalendar`
- `permissions:fileTransferStatusChanged`
- `permissions:getFileTransferStatus`
- `permissions:getRemoteScreenAccessStatus`
- `permissions:openSystemSettings`
- `permissions:requestCalendar`
- `permissions:requestScreenRecording`

### persist

- `persist:commercialization-subscription`
- `persist:find`
- `persist:xiaomi-login-forgot`
- `persist:xiaomi-login-help`
- `persist:xiaomi-login-register`
- `persist:xiaomi-login-verify`
- `persist:xiaomi-manmachine-verify`

### persisted_route

- `persisted_route:main`
- `persisted_route:superXiaoAi`

### privacy

- `privacy:lastKnownNormalStatusChangeTime`

### query

- `query:getRecentApps`

### react-compiler-stub

- `react-compiler-stub:react-compiler-stub`

### recording

- `recording:exit-confirm`
- `recording:get-exit-confirm-kind`
- `recording:reset-uploaded-on-account-switch`
- `recording:settle-before-exit`
- `recording:show-exit-confirm`

### remoteControl

- `remoteControl:askUserRequest`
- `remoteControl:askUserResolved`
- `remoteControl:bind`
- `remoteControl:boundDevices`
- `remoteControl:boundHostDevices`
- `remoteControl:createSession`
- `remoteControl:deleteSession`
- `remoteControl:e2eHarness`
- `remoteControl:fetchSessionMessages`
- `remoteControl:fileTransfer`
- `remoteControl:frame`
- `remoteControl:listBoundDevices`
- `remoteControl:listSessions`
- `remoteControl:permissionRequest`
- `remoteControl:permissionResolved`
- `remoteControl:query`
- `remoteControl:renameSession`
- `remoteControl:respondAskUser`
- `remoteControl:respondPermission`
- `remoteControl:sendUserPrompt`
- `remoteControl:sessionDeleted`
- `remoteControl:sessionFailed`
- `remoteControl:sessionListChanged`
- `remoteControl:sessionRenamed`
- `remoteControl:sessionStatusChanged`
- `remoteControl:stopTurn`
- `remoteControl:subscribeDevice`
- `remoteControl:subscribeRequest`
- `remoteControl:syncAllMaterialFiles`
- `remoteControl:syncMaterialFiles`
- `remoteControl:turnEnd`
- `remoteControl:unbindAllBoundDevices`
- `remoteControl:unbindDevice`
- `remoteControl:unsubscribe`
- `remoteControl:unsubscribeDevice`

### request

- `request:done`
- `request:start`

### resolve-data-url-asset

- `resolve-data-url-asset:error`

### retried

- `retried:0`

### retry

- `retry:exhausted`
- `retry:progress`
- `retry:resolved`

### runWithAgent

- `runWithAgent:false`

### scheduled-task

- `scheduled-task:create`

### scheduledTask

- `scheduledTask:clearAllRuns`
- `scheduledTask:clearRunsByTaskId`
- `scheduledTask:countRuns`
- `scheduledTask:create`
- `scheduledTask:delete`
- `scheduledTask:deleteBatch`
- `scheduledTask:fireEvent`
- `scheduledTask:get`
- `scheduledTask:inAppNotification`
- `scheduledTask:list`
- `scheduledTask:listAllRuns`
- `scheduledTask:listRuns`
- `scheduledTask:runManually`
- `scheduledTask:runUpdate`
- `scheduledTask:statusUpdate`
- `scheduledTask:stop`
- `scheduledTask:toggle`
- `scheduledTask:update`
- `scheduledTask:viewSession`

### screenshot-overlay

- `screenshot-overlay:active-display`
- `screenshot-overlay:cancel`
- `screenshot-overlay:confirm`
- `screenshot-overlay:sample`
- `screenshot-overlay:sample-ready`
- `screenshot-overlay:selected-display`
- `screenshot-overlay:window-rects`

### serviceToken

- `serviceToken:passTokenExpired`

### session

- `session:ended`

### sessionFocus

- `sessionFocus:report`

### shell

- `shell:Desktop`
- `shell:Downloads`
- `shell:Personal`
- `shell:copyFile`
- `shell:copyImage`
- `shell:fileExists`
- `shell:openExternal`
- `shell:openPath`
- `shell:saveImage`
- `shell:showItemInFolder`

### skills

- `skills:changed`
- `skills:delete`
- `skills:download`
- `skills:getConfig`
- `skills:getRoot`
- `skills:list`
- `skills:setConfig`
- `skills:setEnabled`

### skills_manage

- `skills_manage:delete`
- `skills_manage:readIndex`
- `skills_manage:recordHit`

### startup

- `startup:get-timeline`
- `startup:report-milestone`
- `startup:request-loading-visible-ack`

### store

- `store:get`
- `store:remove`
- `store:set`

### superXiaoAi

- `superXiaoAi:conversationMode`
- `superXiaoAi:launchBlocked`
- `superXiaoAi:launchCancelled`

### superXiaoAiWindow

- `superXiaoAiWindow:close`
- `superXiaoAiWindow:destroy`
- `superXiaoAiWindow:hidden`
- `superXiaoAiWindow:open`
- `superXiaoAiWindow:openRequestListenersReady`
- `superXiaoAiWindow:openRequested`
- `superXiaoAiWindow:route`

### supportFile

- `supportFile:clearThumbnailCache`
- `supportFile:getFileIconDataUrl`
- `supportFile:getPresentationBatch`
- `supportFile:getPreviews`
- `supportFile:listAll`
- `supportFile:pruneThumbnailCache`

### sync

- `sync:complete`
- `sync:error`
- `sync:fileChanged`
- `sync:getStatus`
- `sync:request`
- `sync:statusChanged`

### system-thumbnail

- `system-thumbnail:api-unavailable`
- `system-thumbnail:empty-buffer`
- `system-thumbnail:unavailable`

### task

- `task:Y`
- `task:a1234567-1234567890123456`

### TelemetrySafeError

- `TelemetrySafeError:shape_rejected`

### toggle

- `toggle:paused`

### transfer_file

- `transfer_file:transaction_by_origin_message`

### transport

- `transport:lost`
- `transport:restored`

### user

- `user:file_upload`
- `user:inference`
- `user:mcp_servers`
- `user:profile`

### video-thumbnail

- `video-thumbnail:api-unavailable`
- `video-thumbnail:empty-buffer`
- `video-thumbnail:unavailable`

### vite

- `vite:preloadError`

### webview

- `webview:getPreloadPath`

### WebviewRouter

- `WebviewRouter:note`

### window

- `window:isAlwaysOnTop`
- `window:isMaximized`
- `window:layout-constraints`
- `window:navigateWorkspace`
- `window:setAlwaysOnTop`
- `window:setAlwaysShowTransferNotifications`
- `window:showSystemMenu`
- `window:state-changed`
- `window:workspaceView`
- `window:zoom-changed`

### xiaoai

- `xiaoai:checkTextInput`
- `xiaoai:getImagePreDetect`
- `xiaoai:imageDownload`
- `xiaoai:imagePoll`
- `xiaoai:imageSaveToUserPath`
- `xiaoai:uploadFile`
- `xiaoai:uploadProgress`
- `xiaoai:validateFile`

### xiaoai-disabled-stub

- `xiaoai-disabled-stub:xiaoai-disabled-stub`

### xiaoaihost

- `xiaoaihost:bridgeCall`
- `xiaoaihost:cancelMessage`
- `xiaoaihost:emitToHost`
- `xiaoaihost:getRuntimeStatus`
- `xiaoaihost:getStatus`
- `xiaoaihost:get_legacy_sound_tone`
- `xiaoaihost:isReady`
- `xiaoaihost:postMessage`

### xiaomiAccount

- `xiaomiAccount:getToken`

### xiaomihome

- `xiaomihome:controlDisabledAccounts`
- `xiaomihome:getAccessSnapshot`
- `xiaomihome:selectedHomes`
- `xiaomihome:setControlEnabled`
- `xiaomihome:setSelectedHomes`

### xlink

- `xlink:href`

### xml

- `xml:base`
- `xml:lang`
- `xml:space`

### xmlns

- `xmlns:xlink`

### zip

- `zip:add-entries`
- `zip:done`
- `zip:mkdir`
- `zip:pipeline`
- `zip:rewrite-markdown`
- `zip:start`
