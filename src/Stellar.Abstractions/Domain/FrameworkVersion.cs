namespace Stellar.Abstractions.Domain;

/// <summary>
/// Single source of truth for the framework's version string. Lives in
/// Abstractions so every layer (Host's BepInPlugin manifest, Infrastructure's
/// AboutPanel, and any plugin that wants to gate behaviour on a particular
/// framework release) can read the same constant without re-declaring it.
/// Bump this on each user-visible release; Host's <c>BootstrapPlugin.PluginVersion</c>
/// forwards to it so the BepInEx plugin manifest stays in lockstep.
/// </summary>
/// <remarks>
/// BepInEx parses <see cref="Value"/> with SemVer semantics — it rejects
/// trailing letters like <c>0.9.0a</c> ("Skipping type because its version
/// is invalid"). Use SemVer pre-release suffix syntax (<c>0.9.0-alpha</c>)
/// so the chainloader accepts the manifest.
/// </remarks>
public static class FrameworkVersion
{
    /// <summary>
    /// Current framework version. Plain SemVer (no pre-release suffix) keeps the
    /// BepInEx chainloader happy.
    /// 2.44.1 (runtime-only, no API change): portrait drag direction and face light, real names for the Lucy/Natsu transformation skills. 2.44.0 adds <c>GameTextureElement.Opacity</c>: a live, poll-diffed alpha (0..1) for a game-texture icon, e.g. to dim an offline member's class icon; additive (init property, null = opaque as before). Runtime: character portraits show the model's front instead of a mirrored back view.
    /// 2.43.0 (runtime-only, no API shape change): <c>IGameText</c>'s English table rebuilt from the Season 4 game tables (+ a Season 4 design-label supplement), and <c>IGameText.ResolveDisplayName</c> never returns a placeholder game name — its last resort is "Buff &lt;id&gt;" / "Skill &lt;id&gt;".
    /// 2.42.0 adds <c>IPosing.AllExpressions</c> + <c>ExpressionInfo.Kind</c> (via the new base interface <c>IExpressionCatalog</c>): every face in the game's tables, unlocked or not, NPC photo-partner faces included; additive (interface member only the framework implements, init-only property). Runtime: boss HP is read from <c>AttrHp</c>/<c>AttrMaxHp</c> after game patch v1.0.46838.0, and the layout editor shows the cursor while editing.
    /// 2.41.0 (runtime-only, no API change): the game's camera mode no longer ends the photo scene, and <c>IInventory.GetModules</c> reads modules live from the game's Lua mirror (no relog for new modules). 2.40.0 adds <c>SummonOptions.ShowWeapon</c>: keep a summon's weapon drawn (default off = hidden, as before); additive (init property).
    /// 2.39.0 adds <c>MeterRowElement.ReserveNameBadge</c> + <c>MeterRowData.NameBadge</c>/<c>NameBadgeUv</c>: an opt-in fixed slot right after a meter row's name for a small badge (e.g. a teammate head mark); additive (init property + struct fields).
    /// 2.38.0 adds <c>VisibilityLayers.StellarHud</c>: hide only HUD-category Stellar windows (additive enum bit; older frameworks ignore it); it also adds <c>LiveBoxElement</c> (a box that re-lays-out/redraws only itself), <c>IPosing.PosedModel</c> (a posed copy's game model), <c>IPosePlacement</c> on every pose target (<c>SetPlacement</c> / keep-the-copy <c>ResetPose</c> / <c>IsCopy</c>; a placement on you makes a copy of you),<c>ISummons</c> (summon an absent player; <c>ISummoned.Portrait</c>) and <c>ComboRow</c> Picture / Tag / OnAction (portrait, chip and ✕ button per list row).
    /// 2.37.0 adds <c>IPersonVisibility</c> (<c>IPluginServices.PersonVisibility</c>): hide specific people on this screen,
    /// or show only the people you choose (local, cleared with the scene like posing), and
    /// <c>ComboBoxElement.CaptionIsPlaceholder</c> (a muted prompt caption). Additive (a new service property only the
    /// framework implements, an init-only property); 2.37.0 also: the scene freeze keeps the game's own UI animations (DOTween UI tweens, ZUIAnim Animators) on real time (runtime-only).
    /// 2.36.0 adds <c>ComboBoxElement</c> (<c>ComboBoxMode</c> Pick / TypeOrPick, <c>ComboRow</c>): a list searchable by typing, or a
    /// text field with suggestions, on the Pill dropdown pop-up (additive: a new element, all options init-only); 2.36.0 also: photo captures render into an HDR target so bloom from bright light survives (runtime-only).
    /// 2.36.0 also adds <c>IEmotes.All</c> + <c>IEmotes.AllChanged</c>: every body pose in the game's tables, unlocked or not, for local
    /// posing, and <c>EmoteInfo.Kind</c> (<c>EmoteKind</c> Player / Npc photo-partner action). Additive (interface members only the
    /// framework implements; an init-only property, no record constructor change).
    /// 2.35.0 adds rich chat links: <c>ChatMessage.Hypertext</c> (<c>ChatHypertext</c> — ordered text/link <c>ChatTextSegment</c>s,
    /// raw <c>ChatPlaceholder</c>s; position / item / player / home / blueprint shares and loot-roll notices) and <c>ChatMessage.Voice</c>
    /// (<c>ChatVoice</c> length + transcript), plus <c>IChatPositionShare</c> (inherited by <c>IChat</c>): <c>GetSharePosition</c>,
    /// <c>SharePosition</c>, <c>TrackPosition</c> and <c>ChatSendResult.IsPositionShare</c>. All additive (init-only / new base interface). 2.35.0 also adds <c>StackLayer.OnEscape</c>: Esc closes a plugin's own in-window overlay (init-only, additive).
    /// 2.34.0 adds <c>SlicedImageElement</c>, <c>StackLayer.Rect</c> (<c>LayerRect</c>), <c>ImageElement.Crisp</c> and Modern-bar
    /// opt-ins (<c>FillGradient</c>, <c>Gloss</c>, glows, <c>Trail01</c>, <c>OverlayStart01</c>, stripes, <c>Ticks</c>, label options).
    /// 2.34.0 also adds effect placeholder icons: <c>EffectCategory</c>, <c>IGameText.GetEffectCategory</c> and
    /// <c>IGameAssets.LoadEffectPlaceholder</c> / <c>GetEffectPlaceholderPng</c> (moved from CombatMeter 3.0).
    /// 2.33.0 adds <c>MeterRowElement.Style</c> (<c>MeterRowStyle.Rounded</c>, the house-style meter row) and <c>MeterRowData.IsEmptySlot</c> /
    /// <c>EmptyHint</c> (additive init-only / fields); a plugin that sets them needs >=2.33.0. Classic rows unchanged.
    /// 2.33.0 also adds <c>WindowSpec.BackgroundColor</c> / <c>BackgroundCornerRadius</c> (opt-in rounded theme-coloured
    /// Borderless backdrop, a non-layout Image behind the content); unset = unchanged.
    /// 2.33.0 also adds <c>IWindowSizeLimits</c> (<c>control.SetSizeLimits(minW, minH, maxW, maxH)</c> via
    /// <c>WindowSizeLimitsExtensions</c>): runtime resize limits for a Resizable window, min == max locks an axis (additive).
    /// 2.33.0 also adds <c>BubbleElement.OutlineWidth</c> (init-only, 0 = the 1 px ring as before): a thicker outline ring.
    /// 2.33.0 also adds <c>TextElement.CenterCaps</c> (init-only, false = unchanged): centre a label on the face's cap height. 2.33.0 also adds <c>WindowSpec.ContentOpacity</c> (init-only, null = unchanged): fade a window's content, not its background.
    /// 2.33.0 also adds <c>MeterRowElement.Density</c> (<c>MeterRowDensity.Compact</c> / <c>Mini</c>, init-only, Normal = unchanged).
    /// 2.33.0 also adds <c>MeterRowElement.BackingOpacity</c> (init-only, null = unchanged): fade a Rounded meter row's backing only.
    /// 2.32.0 adds <c>SocialSnapshot.Presence</c> / <c>IsOnline</c> / <c>Sections</c> (<c>SocialPresence</c>, <c>SocialSections</c>)
    /// (additive init-only); a plugin that reads them needs ≥2.32.0. Runtime: per-section social cache merge, dye reset/palette hues.
    /// 2.31.0 adds <c>IWardrobePreviewOptions</c> (a base of <c>IWardrobePreview</c>): <c>ShowWeapon</c> and the
    /// <c>Show(self, outfit, dyes, hidden)</c> overload (the outfit's own show/hide state) (additive); a plugin that uses
    /// either needs ≥2.31.0. Runtime: the mouse wheel scrolls a list while one of its rows is being drag-reordered.
    /// 2.30.0 adds <c>IThemeStatusColors</c> (<c>theme.Colors.Success</c>/<c>Danger</c>/<c>Caution</c>), <c>ThemePreset.Sakura</c>
    /// <c>TextElement.MaxLines</c> and <c>TextElement.Height</c>, plus <c>WindowSpec.Topmost</c> and <c>IWindowTopmost</c>
    /// (<c>control.SetTopmost(bool)</c> / <c>control.IsTopmost()</c> via <c>WindowTopmostExtensions</c>), and
    /// <c>ListElement.Gap</c> / <c>Horizontal</c> / <c>CanReorder</c>, and <c>WindowSpec.Prebuild</c> /
    /// <c>PrebuildSignature</c> (build a hidden window ahead of its first open), and
    /// <c>ICombatBuffEffectLookup.TryGetBuffEffectIds</c> (a base of <c>ICombatLookup</c>: per-buff PlayEffect /
    /// Customize effect ids off the wire), and <c>IFrameworkDeveloperMode</c> (a base of <c>IFramework</c>:
    /// read-only <c>services.Framework.DeveloperMode</c> + <c>DeveloperModeChanged</c>) (all additive); a
    /// plugin that uses any of them needs ≥2.30.0. Runtime: window stacking is no longer sticky — <c>BringToFront</c> acts
    /// like a fresh open, a window shown from hidden goes on top of its layer, a fronted HUD rises above Tools/Debug only
    /// until it is hidden.
    /// 2.29.1 is runtime-only (no API change): plugin <c>MainMenuRail</c> buttons stack below the Stellar button and draw
    /// their icon untinted; SquareHandle slider knobs are true circles; slider/hidden-window/Passive-window hit-test fixes.
    /// 2.29.0 adds <c>DropdownElement.CornerRadius</c> (opt-in rounded Pill trigger), <c>VirtualListElement.OnReorder</c>
    /// (opt-in drag-reorder for uniform-row virtual lists) and <c>SocialSnapshot.Party</c> (another player's party roster
    /// from SocialData.team_data); a plugin that uses any of them needs ≥2.29.0.
    /// 2.28.1 is runtime-only (no API change): <c>ICombatSnapshot.ServerNowMs</c> anchors on SyncServerTime
    /// <c>server_milliseconds</c> (field 2) instead of our own echoed PC time (field 1), so it is real server time.
    /// 2.28.0 adds <c>DropdownStyle</c> + the <c>DropdownElement.Style</c> init property (opt-in Pill dropdown look) and
    /// <c>WindowSpec.FrameOpacity</c> (per-window GlassMenu frame opacity override; null follows the global setting);
    /// a plugin that sets either needs ≥2.28.0.
    /// 2.27.2 is runtime-only (no API change): the Korean Han/Eng key and live IME composition work in Stellar text
    /// fields, and the quick-use item bar stays visible while one is focused.
    /// 2.27.1 is runtime-only (no API change): Auto Combo keeps casting while a Stellar text field is focused, and
    /// ellipsized labels re-cut against the final width when a virtual-list row is rebound.
    /// 2.27.0 adds two pure helpers on <c>VariableListMath</c> — <c>TopVisibleIndex</c> (the top visible row without
    /// <c>FirstIndex</c>'s pool clamp) and <c>FindRowById</c> (bounded outward search by <c>RowId</c>) — used by the
    /// variable-list scroll anchor; a plugin that calls them needs ≥2.27.0. The rest of 2.27.0 is runtime-only
    /// (opt-in sticky cursor, game press-check shield, rich-input caret, virtual-list row culling).
    /// 2.26.0 adds <c>IPluginServices.PlayerProfile</c> (<c>IPlayerProfile</c>) — resolve a player's profile
    /// AVATAR IMAGE URL by char/role id. <c>RequestAvatarUrl(long charId, Action&lt;string?&gt; onResult)</c>
    /// issues the game's own <c>Social.GetSocialData</c> RPC (service uuid 901134105, methodId 1, with the
    /// request Mask bit 2 = <c>SocialDataTypeAvatar</c>) and invokes <c>onResult</c> exactly once on the main
    /// (Unity) thread with the full server-supplied <c>https://…png</c> URL read from
    /// <c>GetSocialDataReply.Data.AvatarInfo.Profile.Url</c>, or <c>null</c> when the player has no custom photo
    /// or the request failed. Fire-and-forget and defensive (never throws across the IL2CPP boundary); the proxy
    /// is acquired through the game's own <c>Zservice.ServiceRegister.GetSocialProxy(ZRpcCtrl.Instance, true)</c>
    /// accessor and the returned <c>UniTask&lt;GetSocialDataReply&gt;</c> is polled on the framework tick (the
    /// framework has no compile-time <c>UniTask</c> reference, so it mirrors <c>GameAssetsService</c>'s reflected
    /// <c>Status</c>/<c>GetAwaiter</c>/<c>GetResult</c> poll rather than awaiting). The service returns only the
    /// URL — the consumer owns downloading, caching and texture creation. Intended for chat / nameplate avatars.
    /// 2.26.0 also adds window-element API for chat-style UIs (all <c>init</c> props, not ctor params):
    /// <c>TextElement.RichEmoji</c> / <c>InputElement.RichEmoji</c> (TMP text / TMP_InputField with the game's chat
    /// sprite asset, so <c>&lt;sprite=N&gt;</c> draws as an emoji image — falls back to plain uGUI when TMP or the
    /// rich field is unavailable); <c>InputElement.FocusRequest</c> (counter token: a change focuses the field with
    /// the caret at the end); <c>InputElement.Placeholder</c> (polled hint text shown while the field is empty, both
    /// field kinds); <c>VirtualListElement.OnAtBottomChanged</c> (reports the stick-to-bottom pin decision)
    /// and <c>ScrollToBottomRequest</c> (counter token: forces the bottom pin until unmeasured rows settle) —
    /// VariableHeight + StickToBottom only; <c>SelectableElement.OnRightClick</c> (right-button-down, ticker hook,
    /// FrontWindowBlocks-aware); <c>ListElement.OnReorder(from, to)</c> (ticker-driven drag reorder,
    /// remove-then-insert indices, never fires for a no-op). <c>IWindowHost.PrewarmText(string)</c> is a new member
    /// WITH a default no-op body (implementors keep compiling): the framework rasterizes the text's missing TMP glyphs
    /// a few per rendered frame (≤8 glyphs / ~3 ms) ahead of layout — a plugin that calls it needs ≥2.26.0.
    /// <c>HitchProbe.Count(name, n)</c> adds per-frame <c>[Hitch]</c> event counters (<c>name=#N</c>).
    /// Rendering changes behind the same release (login chat-history freeze fix, 0.9–4.3 s → ~70 ms): TMP dynamic
    /// faces sample at 48 pt / pad 5 instead of 90 / 9 (~3.5× cheaper per glyph, same SDF spread), and a
    /// variable-height <c>VirtualListElement</c> keeps at most 8 not-yet-measured rows active at once (the rest
    /// stay inactive until a latch frees budget; Conditionals inside an inactive slot don't poll or lazy-build).
    /// Additive throughout — binary-compatible with plugins built against ≤2.25.5.
    /// 2.26.0 also adds chat/whisper API (all init-only props, new types, or default-implemented members):
    /// <c>ChatMessage.TargetId</c> (decoded <c>ChatMsgInfo.target_id</c>, a charId) and <c>ChatMessage.PeerId</c> (the
    /// other party of a whisper — sender, or target when the sender is self; private history batches tagged from the
    /// request's <c>target_id</c>; <c>ChatTarget.Reply</c> uses it); client-generated SYSTEM notices ("Obtained …")
    /// captured by a Lua wrap of the chat VM's <c>SetReceiveSystemMsg</c> (polled 4 Hz in-world, no Lua→C# callback)
    /// and raised on <c>IChat.MessageReceived</c> as <c>ChatChannel.System</c> with <c>ChatMessage.SystemLabel</c>/
    /// <c>SystemType</c>/<c>SystemRefId</c>; the server-driven send cooldown from <c>SendChitChatMsgReply.cd_end_time</c>
    /// (Unix seconds) via <c>IChat.TryGetSendCooldown(channel, out remainingSeconds)</c> + <c>IChat.SendResult</c>
    /// (<c>ChatSendResult</c>, <c>ErrorTooFrequent</c> = 5211) — both default-implemented on <c>IChat</c>; and
    /// <c>IPluginServices.Friends</c> (<c>IFriends</c>: <c>Friends</c> / <c>PrivateChats</c> / <c>Changed</c> polled from the
    /// game's Lua data every 2.5 s in-world, plus queued <c>RequestPrivateHistory</c> / <c>MarkPrivateRead</c> /
    /// <c>CreatePrivateChat</c> / <c>ClosePrivateChat</c> run as the game's own coroutine VM calls). A plugin that CALLS
    /// any of these needs ≥2.26.0.
    /// 2.25.5 is a fix: switching chat tabs/channels (any <c>ResetScroll</c> on a variable-height
    /// <c>VirtualListElement</c>) — and, more briefly, a burst of new messages — no longer FLASHES the rows
    /// overlapping each other for a couple of frames before they settle into place. On a <c>ResetScroll</c> every
    /// row's latched height is cleared (<c>ResetState</c>), so for the 2-3 applies it takes <c>MeasureActiveSlots</c>
    /// to re-latch them each row falls back to the seed/running-average ESTIMATE (the chat consumer seeds
    /// <c>RowHeight</c> 28px, shorter than a real wrapping bubble); <c>BuildOffsets</c> packed the rows at that
    /// too-short estimate while <c>Reposition</c> sized each slot to its real content, so adjacent rows visibly
    /// OVERLAPPED inside the clipped viewport until the real heights latched and the offsets rebuilt. Now
    /// <c>Reposition</c> PARKS any row whose height is not yet latched off-screen (a large positive y, above the
    /// viewport top where the ScrollRect viewport's <c>RectMask2D</c> clips it) instead of drawing it at its estimate
    /// offset — the slot stays ACTIVE and sized so <c>MeasureActiveSlots</c> can still measure it, and the apply it
    /// latches, <c>Reposition</c> re-runs and snaps it on-screen at its true offset. The viewport briefly blanks
    /// (~2 frames) on a tab switch rather than flashing overlapped rows; steady state and scrolling of
    /// already-measured rows are unchanged (a measured row always takes the on-screen branch). Infrastructure-only
    /// (<c>VariableListBinding.Reposition</c> in <c>WindowBuilder.VariableList.cs</c>); <c>VariableListMath</c> and
    /// the <c>VirtualListElement</c> API are unchanged — no API change, binary-compatible with all existing plugins
    /// (chat consumers like ChatTools need no rebuild).
    /// 2.25.4 is a fix: a variable-height <c>VirtualListElement</c> (the 2.25.0 measured/wrapping chat log of
    /// <c>BubbleElement</c> rows) no longer leaves a tall empty GAP below a freshly appended message (the text also
    /// briefly wrapped one character per line before snapping to size). This was a regression introduced by 2.25.3's
    /// own measure-once cache: a row's height latched from the FIRST reading taken while the slot was active, but
    /// <c>BubbleElement</c> solves the row's WIDTH a tick LATER (<c>BubbleBinding</c>), so that first reading was taken
    /// at ~0 width — the text wrapped to ~1 char per line → a hugely tall preferred height that got locked in
    /// permanently even after the text visually corrected. The latch policy is now "measure until stable, then latch":
    /// a height is committed only after two CONSECUTIVE measurements agree within a small epsilon (<c>StableEps</c>),
    /// which waits out the width-solve lag without depending on its exact timing (a pre-width-solve tall reading never
    /// matches the next settled one, so it stays provisional and never latches). A settled on-screen row is still
    /// latched and never re-measured, so 2.25.3's no-jitter property is fully preserved. Infrastructure-only
    /// (<c>VariableListBinding</c> in <c>WindowBuilder.VariableList.cs</c>); <c>VariableListMath</c> and the
    /// <c>VirtualListElement</c> API are unchanged — no API change, binary-compatible with all existing plugins
    /// (chat consumers like ChatTools need no rebuild).
    /// 2.25.3 is a fix: a variable-height <c>VirtualListElement</c> (the 2.25.0 measured/wrapping list — a chat
    /// log of <c>BubbleElement</c> rows) no longer JITTERS while you scroll. The rows would "shift back and forth"
    /// vertically mid-scroll because the renderer re-read every visible slot's uGUI preferred height EVERY apply:
    /// sub-pixel layout jitter — compounded by the <c>BubbleElement</c> width-solve settling one tick behind — let
    /// a SETTLED on-screen row's measured height cross the 0.5 px change threshold frame-to-frame, and each crossing
    /// rebuilt the cumulative offsets and re-drove the scroll position, fighting the ScrollRect's own inertia. The
    /// height model is now a per-DATA-INDEX cache: each row is measured ONCE (the apply after it binds and lays out)
    /// and never re-measured, so a settled visible row is pinned and cannot wobble. A stored height is dropped and
    /// re-measured only on a viewport-WIDTH change (rows re-wrap), <c>ResetScroll</c> (tab switch), or a Count
    /// DECREASE (rows dropped/filtered/front-dropped → indices remap); an append (Count INCREASE) keeps the cache
    /// and measures only the new tail rows. The topmost-visible anchor compensation (unchanged) now fires only on a
    /// row's one-time estimate→measured correction as it scrolls into view, not every tick, so append +
    /// stick-to-bottom + tab-switch behaviour is preserved. Infrastructure-only (<c>VariableListBinding</c> in
    /// <c>WindowBuilder.VariableList.cs</c>); <c>VariableListMath</c> and the <c>VirtualListElement</c> API are
    /// unchanged — no API change, binary-compatible with all existing plugins (chat consumers like ChatTools need
    /// no rebuild).
    /// 2.25.2 is a fix: login chat HISTORY is correctly filed by channel again — the 2.25.1 fix did not work
    /// in-game. 2.25.1 moved the per-request channel capture to a Harmony prefix on
    /// <c>ZTcpClient.Send(ReadOnlySpan&lt;byte&gt;)</c>, but the game's own RPC never calls that overload (it is a
    /// plugin/helper entry — the prefix fired ZERO times for game traffic), and chat can route over UDP/KCP
    /// entirely, so nothing was ever stored and every login history batch resolved <c>Unknown</c> (messages appeared
    /// under NO channel tab). The capture now sits on the transport-agnostic
    /// <c>ZRpcImpl.SendBytes(uuid, stubId, callId, methodId, pbData, pbSize, framePack)</c> — above the TCP/UDP
    /// split, cold, public (<c>PosingSendTap</c> already patches it and proved it fires) — which carries BOTH the
    /// <c>call_id</c> and the raw request body as plain params: the channel is parsed off the body argument (the
    /// proven pre-2.25.1 source) and keyed by <c>call_id</c> in one invocation, with no cross-site/thread
    /// correlation. The call_id-keyed Return resolve (unconditional <c>TryRemove(callId)</c>), the map bounding, and
    /// the per-sender fallback are unchanged. Infrastructure-only — no API change, binary-compatible with all
    /// existing plugins (chat consumers like ChatTools need no rebuild).
    /// 2.25.1 is a fix: login chat HISTORY is no longer mislabeled with the wrong channel (e.g. Party/Guild
    /// history showing under World). The framework back-fills a history batch's channel by correlating its
    /// <c>GetChipChatRecords</c> reply to the channel that was requested; that correlation was a positional FIFO
    /// (<c>_pendingHistoryChannels</c>) whose dequeue sat AFTER the empty/invalid early-returns, so the FIRST
    /// requested channel with EMPTY login history never dequeued and left its stale channel at the queue head for
    /// the next non-empty batch to mis-claim (and it also broke under out-of-order RPC replies). Now the channel is
    /// keyed by the RPC <c>call_id</c>: the <c>ZTcpClient.Send</c> prefix records <c>call_id -&gt; channel_type</c>
    /// for each outbound GetChipChatRecords, and the Return resolves it with an UNCONDITIONAL <c>TryRemove(call_id)</c>
    /// (so an empty batch removes its own entry and poisons no other, and the map never leaks); a Return with no
    /// recorded id stays Unknown and falls through to the existing per-sender channel hint. The map is bounded
    /// (evict-oldest). The redundant <c>ZRpcImpl.ProxyCall</c> channel-capture patch was retired. Infrastructure-only
    /// — no API change, binary-compatible with all existing plugins (chat consumers like ChatTools need no rebuild).
    /// 2.25.0 adds VARIABLE-HEIGHT virtualization to <c>VirtualListElement</c> via two init props:
    /// <c>VariableHeight</c> (opt into measured rows — each pooled slot's uGUI preferred height is measured after
    /// it binds to a data index, with un-measured rows using <c>RowHeight</c> as a running-average estimate; a
    /// per-index height model + cumulative offsets position the slots and derive the content height, so a long
    /// history of WRAPPING rows — e.g. chat bubbles — renders with only ~viewport+buffer GameObjects) and
    /// <c>StickToBottom</c> (newest-at-bottom: start scrolled to the bottom, keep pinned on append while at the
    /// bottom, preserve position when scrolled up). A measurement that replaces an estimate anchors to the topmost
    /// visible row so the view does not jump. New pure math helper <c>VariableListMath</c> (BCL, unit-tested).
    /// Both props default off → the uniform fixed-<c>RowHeight</c> path is byte-identical; init-props only, so
    /// additive and binary-compatible with plugins built against ≤2.24.0.
    /// 2.24.0 adds <c>BubbleElement</c> — a content-hugging rounded "chat bubble" / card for window UIs: a
    /// <c>FillColor</c>-tinted rounded sliced background (alpha honoured, so translucent bubbles work; null = a
    /// themed default) hosting one child with <c>PaddingX</c>/<c>PaddingY</c>. Its width HUGS the child's preferred
    /// width (short label → narrow bubble; long sentence → wide), capped at <c>MaxWidth</c> (0 = the available/parent
    /// width) past which a wrapping child flows to multiple lines and the bubble grows in height — the content-size
    /// measurement a plugin cannot do itself. <c>CornerRadius</c> 0 reuses the <c>SelectableElement</c> chip, &gt; 0
    /// bakes a rounder sprite. Purely visual (click-through-neutral — wrap it in a <c>SelectableElement</c> to make
    /// it clickable). New record only — additive, binary-compatible with plugins built against ≤2.23.0.
    /// 2.23.1 is a fix: the Module Optimizer produces results again after the <c>release_3.7_2</c> game
    /// patch moved each module part's magnitude into <c>Item.ModPartLevel.Levels</c> (per-attribute module
    /// leveling); the old positional read returned 0 for every part, so Optimize scored every combo at ~0.
    /// <c>PandaInventoryPullReader</c> now reads the value from <c>Item.ModPartLevel.Levels[attrId]</c> with a
    /// positional fallback for pre-<c>3.7_2</c> builds. Infrastructure-only — no API change, binary-compatible
    /// with all existing plugins. PR #129.
    /// 2.23.0 adds <c>IPluginServices.Voice</c> (<c>IVoiceInjection</c>) — play audio into the game's OUTGOING
    /// team-voice stream (mixed with the live mic) through a process-wide native DirectSound capture hook and a
    /// shared 16-source mixer: <c>IVoiceInjection</c> (<c>LoadFileAsync</c> WAV/MP3/WMA/M4A, <c>LoadPcm</c> for
    /// TTS/generated audio, <c>CreateSource</c>, <c>SetUplinkPolicy</c>, <c>Available</c>/<c>Status</c>),
    /// <c>IVoiceSource</c> (clip/volume/loop/play/stop/position, <c>PlayOnce</c>), <c>IVoiceClip</c> and
    /// <c>VoiceInjectionStatus</c>. Sources a plugin creates are auto-disposed on plugin teardown (mirrors
    /// <c>IHarmonyHost</c>); the uplink DSP policy is process-global, last-writer-wins, auto-restored when nothing
    /// plays. New services + records only — additive, binary-compatible with plugins built against ≤2.22.1.
    /// 2.22.1 is a fix: clicking a Stellar window button no longer leaves it selected in the EventSystem (which
    /// routed WASD into chat instead of moving the character). No API change.
    /// 2.22.0 adds <c>IInputShield.IsPointerOverGameUi</c> (is the pointer over the game's own interface, not a Stellar
    /// window — a free camera that shows the game interface leaves clicks on it to the game). Additive.
    /// 2.21.0 adds Korean (<c>"ko"</c>, 한국어) as a UI language: <c>ILocalization.Language</c> may now return
    /// <c>"ko"</c> and plugins can ship <c>Lang/ko.json</c>; "Follow game client" maps the game's Korean client.
    /// Hangul font coverage added to the overlay font chains. Additive.
    /// 2.20.0 adds the game photo screen's full hide list as <c>VisibilityLayers</c> (<c>SelfCharacter</c>,
    /// <c>OwnSpiritEcho</c>, <c>Strangers</c>, <c>Friends</c>, <c>Party</c>, <c>Guild</c>, <c>NonPlayers</c>, <c>Enemies</c>,
    /// <c>Weapons</c>, <c>Collectibles</c>, <c>OtherSpiritEchoes</c>; sets <c>PlayerGroups</c>/<c>World</c>; legacy layers
    /// unchanged), <c>IHotkeys.IsActionHeld</c> (level query, default-implemented) and the <c>[</c> <c>\</c> <c>]</c>
    /// keys (<c>StellarKeyCode.LeftBracket</c>/<c>Backslash</c>/<c>RightBracket</c>). Additive.
    /// 2.19.1 fixes expired potion/food buffs staying in <c>ICombatLookup.BuffsFor</c> (a RemoveLayer that leaves no layers
    /// now ends the buff). No API change.
    /// 2.19.0 adds <c>InputElement.SingleLine</c> (a true one-line field: never grows, scrolls sideways, strips pasted
    /// newlines, Enter submits and ends editing; a submit grace on <c>IsFocused</c> keeps Enter from opening chat),
    /// <c>TextAreaElement</c> (fixed-height multi-line box with a themed scrollbar; <c>Lines</c>, <c>ReadOnly</c>) and
    /// per-row <c>BarElement.FillColorFn</c>/<c>LabelColorFn</c>; fixed-box fields pin <c>layoutPriority</c> 2. Additive.
    /// 2.18.0 adds <c>XYPadElement</c>: a two-axis pad (grid + centre crosshair + dot; click or drag sets X/Y over
    /// [Min, Max], Y up; <c>Set</c> on every drag frame like <c>SliderElement</c>; <c>Size</c>, <c>GridLines</c>). Additive.
    /// 2.17.1 is the stable release of the 2.17 line (identical code to the 2.17.0 testing build).
    /// 2.17.0 adds ReShade support: <c>IReShade</c> (<c>IPluginServices.ReShade</c> — effects on/off, technique toggles by
    /// effect file + name, preset switching, shader/texture search paths; unavailable and a no-op without ReShade and
    /// the Stellar bridge add-on), <c>IPluginDownloads</c> (<c>IPluginServices.Downloads</c> — sha256-pinned https
    /// downloads, optionally unzipped, into the plugin's own data folder), <c>CaptureRequest.ApplyReShade</c> (default
    /// true: a photo carries ReShade's active effects; a shaped photo skips depth-based ones for that photo only) and
    /// <c>CaptureResult.Notes</c> (for example "ReShade was not ready — photo taken without it."). Additive.
    /// 2.16.0 adds hiding yourself and effects by caster: <c>VisibilityLayers.Self</c> and the four effect layers
    /// (<c>EffectsMine</c>/<c>EffectsParty</c>/<c>EffectsOthers</c>/<c>EffectsMonsters</c>, <c>VisibilityLayerSets.Effects</c>).
    /// 2.15.0 adds posing by person: <c>IPosing</c> / <c>IPoseTarget</c> (the local player live, other players as a
    /// local photo copy, NPCs as a generated model; action + moment, held expression, head/eye look, facing; available
    /// in the world with or without the free camera; every touched person reset when the scene ends — zone change,
    /// cutscene, the game's camera mode, disconnect — or on despawn or unload; the scene freeze never holds the local
    /// player) plus the domain types
    /// <c>PersonKind</c>, <c>PersonInfo</c>, <c>ExpressionInfo</c>, <c>LookMode</c>, <c>LookPart</c>,
    /// <c>PoseTargetState</c>, <c>PoseResult</c>; <c>IEntityPicker</c> also picks NPCs. Additive.
    /// 2.14.0 adds the free-camera contracts on top of 2.13.0's photo services:
    /// <c>ICameraOverride</c>/<c>ICameraControl</c> (exclusive, main-thread-only camera takeover with a 60 m
    /// hard leash and a <c>CameraReleaseReason</c> raised on every forced release), <c>IInputShield</c>/
    /// <c>IInputShieldHandle</c> (reference-counted game-input blocking plus raw keyboard/mouse reads for the
    /// holder), <c>ISceneFreeze</c> (freezes entity animation, effects and — budget permitting — drawn
    /// positions), <c>IEmotes</c> (the local player's unlocked emote wheel + <c>PlayAsync</c> through the
    /// game's own action, no packet construction), <c>ICombatState</c> (local-player in-combat, event-driven)
    /// and <c>IEntityPicker</c> (screen-point → <c>EntityId</c> hit-testing for <c>IEntityTransforms</c>).
    /// Domain-only additions: <c>CameraPose</c>, <c>CameraReleaseReason</c>, <c>EmoteInfo</c>, <c>EmoteResult</c>.
    /// Every service is implemented and wired on <c>IPluginServices</c>; <c>IInputShieldHandle.TextFieldFocused</c>
    /// reports a focused Stellar text field so a holder can ignore keys typed into a panel. Additive,
    /// binary-compatible with plugins built against ≤2.13.0.
    /// 2.13.0 — photo services: <c>IScreenCapture</c>, <c>ISceneVisibility</c>, <c>IRenderLook</c>, <c>IPhotoModeState</c>
    /// (<c>IPluginServices.ScreenCapture</c> / <c>.SceneVisibility</c> / <c>.RenderLook</c> / <c>.PhotoMode</c>). Additive only.
    /// 2.12.0 adds <c>HitchProbe</c> (diagnostics-gated render-frame hitch attribution) and makes windows cheaper:
    /// a hidden window is parked (deactivated) rather than destroyed, ConditionalElement branches build on first
    /// show, and meter debuff cells are created on demand. Additive only.
    /// 2.11.0 adds player spec from talent root buffs: <c>ICombatSpec.TryGetTalentSpec</c>, <c>CombatEvent.SpecChanged</c>
    /// and <c>CombatEvent.EntityBuffsSeeded</c> (a player's full buff set when they appear). Additive only.
    /// 2.10.0 adds <c>ILoadoutSave</c> (<c>IPluginServices.LoadoutSave</c>): <c>SaveCurrentToAsync(index)</c> saves the
    /// WORN setup into another saved loadout through the game's own <c>AsyncSaveRolePlan</c> wrapper (refused
    /// without dispatch for the worn / unknown loadout or while a switch or save is in flight), and
    /// <c>HasUnsavedChanges</c> — the game's own <c>CheckRolePlanIsChange</c>, cached and re-evaluated on the
    /// container-merge event, the loadout-list re-read and after a save (never on a timer). Additive only.
    /// 2.8.3 adds <c>IEntityPortrait.ShowWeapon</c> (hide the subject's weapon in the 3D portrait) and
    /// <c>IEntityPortrait.LightPreset</c> (<c>-1</c> = Scene/dynamic, <c>0..4</c> = custom,
    /// environment-independent creature-light profiles rebased on the real HDR scene scale), with the
    /// camera controls (<c>Orbit</c>/<c>Zoom</c>/<c>Pan</c>/<c>SetViewport</c>) factored onto a new base
    /// <c>IEntityPortraitView</c> (<c>IEntityPortrait : IEntityPortraitView</c>) so each interface stays
    /// under the STELLAR0005 8-member cap. The portrait's custom creature light is world-isolated: the five
    /// shared creature-light shader globals are captured before the portrait's CommandBuffer draw and
    /// restored byte-identical after, so in-world characters are unaffected regardless of frame timing. Also
    /// adds <c>BarElement.LabelColor</c> (<c>ColorRgba?</c>) — a per-bar override for the inside label colour
    /// that wins over the theme's muted tone (default <c>null</c> keeps every existing bar byte-identical).
    /// Additive members + a new base interface; binary-compatible with plugins built against ≤2.8.2 EXCEPT a
    /// plugin that CALLS the camera methods moved onto <c>IEntityPortraitView</c> must be recompiled (only
    /// EntityInspector consumes them, rebuilt in tandem). Consumed by StellarEntityInspectorPlugin.
    /// 2.8.2 is a fix: a player-stats sampling pass in which NO attribute read is no longer
    /// allowed to mark those attributes permanently unreadable. The local-player entity exists for
    /// several ticks before its attribute sheet is populated, so a pass taken inside that login
    /// window missed every subscribed id and latched them all for the life of the process — Stat
    /// Inspector then showed "—" for every tracked stat until the client was relaunched (owner
    /// report 2026-09-21). The decision moved out of the reflection probe into the pure,
    /// unit-pinned <c>AttrReadabilityMemo</c>: a pass may condemn its misses only once the attribute
    /// sheet is known populated — a live read in the same pass, or the caller's explicit readiness
    /// signal — so the anti-spam for genuinely absent ids such as 11760 / 11980 is unchanged. The
    /// verdict itself now EXPIRES after 60 s and the id is probed once more, so an attribute the game
    /// publishes late (11951 on a test client) appears within a minute instead of dashing for the
    /// session; re-subscribing an attribute re-probes it at once, and a logout forgets every verdict.
    /// Infrastructure/Application only — no API change, binary-compatible with all existing plugins.
    /// 2.8.0 adds <c>MeterRowData.LabelStyle</c> (<c>MeterLabelStyle</c> Plain / Outline / Shadow): how the
    /// two values drawn on a meter row's bar stay readable over the fill — CombatMeter 2.10.0 can paint the
    /// bar with the class crest colour (yellow / green / orange), where plain white text had a contrast of
    /// 1.4–2.0 (owner 2026-09-09: "text on meter is barely readable" → "it should be option for players").
    /// Outline = the stat HUD's readability halo (<c>UGuiPrimitives.AddReadabilityOutline</c>, 1.1 px);
    /// Shadow = a soft dark shade under the value whose strength follows the fill's luminance. Default Plain
    /// keeps every pre-2.8 plugin's rows byte-identical. Additive API; binary-compatible.
    /// 2.8.1 is a fix: the Steam Class::Init injection guard (<c>Il2CppClassInitFix.EnsureSeeded</c>) is now
    /// armed BEFORE user plugins load, not only inside the tick host's install (which ran AFTER plugin
    /// construction). A plugin that injects an IL2CPP type in its constructor (e.g. an enabled overlay like
    /// Minimal Nameplate) previously crashed the Steam <c>StarSEA_STEAM</c> build at boot because the guard
    /// wasn't seeded yet. Infrastructure/boot-order only — no API change, binary-compatible with all existing
    /// plugins.
    /// 2.7.4 is a fix: repairs Il2CppInterop's IL2CPP type injector on game builds whose
    /// <c>GameAssembly.dll</c> codegen defeats <c>InjectorHelpers.FindClassInit()</c>'s hardcoded
    /// <c>Class::Init</c> byte-signature scan — it mis-resolves to a bad pointer and hard-crashes the
    /// CLR (<c>0x80131506</c>) at the FIRST <c>ClassInjector.RegisterTypeInIl2Cpp</c>. Observed on the
    /// Steam <c>StarSEA_STEAM</c> build (separate SKU compile; the standalone <c>StarSEA</c> resolves
    /// fine). The framework now pre-seeds the process-global <c>InjectorHelpers.ClassInit</c> with
    /// Il2CppInterop's own documented substitute (<c>il2cpp_class_has_references</c>) before its first
    /// injection, so the broken scan is skipped; harmless on builds where the scan already worked (the
    /// substitute is the library's own fallback). Infrastructure-only (<c>Il2CppClassInitFix</c>) — no API
    /// change, binary-compatible with all existing plugins. See
    /// <c>docs/recon/steam-client-classinit-injection.md</c>.
    /// 2.7.3 is the STABLE release of the 2.7 line: same code as the 2.7.2 testing build, promoted
    /// to the stable channel (2.7.2's version number was already taken by that testing release, and
    /// a taken version is never re-minted — the promotion rides a patch bump). No API change.
    /// 2.7.2 carries the 2.6.3 native-UI layout fixes and the 2.6.4 <c>IPlayerIdentity.CharId</c> API into the 2.7.x (rDPS groundwork) line — additive, binary-compatible with ≤2.7.1.
    /// 2.7.1 carries the 2.6.2 Deep-Slumber loadout hotfix into the 2.7.0 (rDPS groundwork) line — no API change.
    /// 2.6.4 adds <c>IPlayerIdentity.CharId</c> — the local character's stable id
    /// (char-record-backed, known before the world entity syncs; <c>0</c> when unknown),
    /// so plugins can key per-character storage instead of colliding across characters
    /// on one account. Additive (a new interface member + getter): binary-compatible with
    /// plugins built against ≤2.6.3, but a plugin that CALLS <c>CharId</c> needs this
    /// framework (LoadoutSwitcher/Wardrobe bump their min to 2.6.4). Abstractions/Application
    /// surface only; built on v2.6.3 (native-UI layout fixes + the 2.6.2 Deep-Slumber
    /// cross-loadout factor-move fix).
    /// 2.6.3 is a fix: native game-UI elements you have repositioned (quest tracker,
    /// boss HP bar, etc.) survive a resolution round-trip, no longer ratchet on
    /// repeated hide/show, and fall back to the game's default pose at an
    /// unconfigured resolution. The <c>SetRect</c> idempotent guard now keys on
    /// (target, anchoredPosition, curatedSize) equality; adds
    /// <c>INativeUiAdapter.RestoreOriginalPose</c>. Infrastructure/Application-only
    /// (native-UI positioning) — no plugin API change, binary-compatible.
    /// 2.6.1 is a fix: <c>IWardrobe.GetWornWeaponSkin</c> reports "no weapon skin" as
    /// <c>SkinId 0</c> again. The Wardrobe's ⊘ tile is not skin 0 — the game stores the
    /// current weapon's ORIGIN row id (a concrete <c>WeaponSkinTable</c> row per weapon
    /// family), so capture saved a specific skin and re-applying the outfit forced that
    /// look. Infrastructure-only (capture chunk) — no API change, binary-compatible.
    /// 2.4.1 is a fix: the framework-only "Cannot perform this action during combat"
    /// toast (~every 5s in sustained open-world combat) is gone. Root cause: every
    /// CharSerialize merge re-armed the loadout refresh, whose weapon-VM
    /// <c>SyncProjectList</c> RPC the server rejects in combat (ErrStateIllegal 3202)
    /// and the game's own wrapper toasts. <c>PandaLoadoutProbe.DecideRefresh</c> now
    /// defers ONLY that RPC while the local player is in combat (game's own check),
    /// keeping the pending/first-refresh state armed so exactly one refresh fires at
    /// combat end; the RPC-free live-state re-read keeps running in combat.
    /// Infrastructure-only — no API change, binary-compatible with all existing plugins.
    /// (2.4.0 shipped the Wardrobe surface but did not bump this constant; 2.4.1
    /// realigns it.)
    /// 2.2.0 is the live-build release. Adds <c>ILoadout.LiveState</c> (<c>LiveLoadoutState</c> — the
    /// live class + talents, never a saved plan), <c>ILoadout.LiveStateChanged</c> (ONE game-tick event
    /// covering the whole build: equipped gear/module slots, class, talent stage/nodes, the equipped
    /// Battle Imagine pair, and Deep-Slumber — raised only after the framework's re-read actually changed
    /// what it serves, so a consumer may treat it as "the setup I can read right now is the new one"),
    /// and <c>IPluginServices.DeepSlumber</c> (<c>IDeepSlumber</c>) — the live Deep-Slumber Psychoscope
    /// (season cultivate) state: season levels, lines, areas, socketed cards and node levels, read live
    /// per call. <c>IInventory.SelfGearChanged</c> widens from gear-only to the local player's BUILD-state
    /// signal (it now also fires on talent field-61 and season-cultivate field-101 dirty deltas).
    /// <c>IResonanceState.Installed</c> keeps its shape but changes SOURCE and id space: the equipped
    /// Battle Imagines are now read from the skill hotbar's aoyi slots 7/8 as aoyi SKILL ids (resolve via
    /// <c>IGameDataResonance.GetImagineForSkill</c>) because <c>CharSerialize.resonance</c> (wire field 28)
    /// is never re-serialized on an in-session swap. Internally the framework's last per-tick game reads
    /// are gone — live-state capture and the dungeon defeated count are both event-driven now
    /// (container-merge / scene-attr sync). New members + a new service only — additive, binary-compatible
    /// with plugins built against ≤2.1.0.
    /// 2.1.0 adds <c>IPluginServices.Localization</c> (<c>ILocalization</c>) — a plugin-scoped UI-text
    /// localizer. A plugin ships four embedded <c>Lang/{en,ja,th,id}.json</c> catalogs and calls
    /// <c>Localization.T(key)</c> / <c>TFormat(key, args)</c>, resolved to the active language (English
    /// fallback, then the key literal). The framework auto-discovers each plugin's catalogs at load, and
    /// Stellar's own settings UI is now localized in English / 日本語 / ไทย / Bahasa Indonesia
    /// (Settings → Themes → Language, defaulting to Follow-game-client). Adds <c>ILocalizationControl</c>
    /// (Settings-facing, NOT on <c>IPluginServices</c>). New service only — additive, binary-compatible with
    /// plugins built against ≤2.0.3.
    /// 1.18.1 is a fix: game-region detection matches the running
    /// executable by name PREFIX (<c>StarSEA</c> = SEA, <c>StarASIA</c> = JP) rather than exact
    /// filename, so the Steam build's <c>StarSEA_STEAM.exe</c> resolves to SEA instead of Unknown
    /// (which had made upload plugins withhold every run). Detection-logic only — no API change,
    /// binary-compatible with all existing plugins.
    /// 1.18.0 adds <c>SliderElement.SquareHandle</c>, an OPT-IN knob that is
    /// exactly <c>HandleSize</c> square. Unity's <c>Slider</c> drives the handle's cross-axis anchors to
    /// full stretch every frame, so by default <c>HandleSize</c> ADDS to the row height instead of setting
    /// the knob's height — a 13px handle in a 16px row draws a 13×29 capsule (measured 2026-07-30). The
    /// stretched shape stays the default on purpose: every existing slider already renders that way, and
    /// correcting it globally would restyle every plugin's sliders at once. Additive only — no existing
    /// slider changes appearance, and drag behaviour is identical (the value maps from the container's
    /// width, which is untouched). 1.17.0 adds <c>ActorState</c> and
    /// <c>CombatEvent.EntityStateChanged</c> (2026-07-28 entity-state-death-signal spec):
    /// the client's own entity state-machine transitions (death, break phase), surfaced on
    /// the existing <c>ICombatEvents</c> stream — no service interface gains a member, so
    /// the STELLAR0005 8-member ceiling is untouched. Lets plugins (e.g. the CombatMeter's
    /// <c>BossKill</c>) know an entity died without inferring it from HP reaching zero,
    /// which scripted kills never do. Field-proven sourcing, after three recon rounds (see
    /// <c>recon/entity-state-death-signal-notes.md</c>): <c>Panda.ZGame.ZStateDead.OnEnter</c>
    /// fired for all ten deaths in the owner's confirming run and is the sole installed
    /// death source; <c>Panda.ZGame.ZStateBreaking.OnEnter</c> (untested, not disproven —
    /// no break phase occurred in that run) is its kept sibling. The originally-spec'd
    /// <c>EntityCtrlDead.OnEnter</c> stayed silent across those same ten deaths (disproven)
    /// and the wider <c>ZStateMachine.onStateChanged</c>/<c>EnterState</c> hooks tried in
    /// between were dropped for cost, not correctness — <c>EnterState</c> also resolved
    /// every one of the ten deaths correctly and remains a documented, field-proven fallback
    /// if <c>ZStateDead</c> is ever removed/renamed, just not installed by default because it
    /// fires on every actor's every transition rather than only the one that matters. New
    /// enum + new discriminated-union case only — additive, binary-compatible with plugins
    /// built against ≤1.16.1.
    /// 1.15.0 adds <c>IPluginServices.Data</c> — an
    /// <c>IPluginDataStore</c> giving each plugin its own binary file storage
    /// (<c>Write</c>/<c>Read</c>/<c>Delete</c>/<c>List</c>, never-throws, path-traversal-safe)
    /// for data too large/opaque for <c>IConfigSection</c>; rooted OUTSIDE the plugin-scan
    /// dir. New service only — additive, binary-compatible with plugins built against ≤1.14.0.
    /// 1.14.0 adds <c>EntityVitals.HasHpObservation</c> (MaxHp-only
    /// observations no longer read as dead; init-prop, binary-compatible), AOI-appear vitals
    /// seeding, <c>PartyMember.FastSyncState</c> (raw TeamMemberFastSyncData.state transport;
    /// init-prop), and <c>IDungeonState.CurrentFlowState</c>/<c>FlowStateVersion</c>
    /// (EDungeonState surfaced with a poll-friendly transition counter) — all additive,
    /// binary-compatible with plugins built against ≤1.13.0.
    /// 1.13.0 adds <c>IExchange.GetStallSubcategoryMap</c>
    /// (live StallDetailTable membership). 1.12.0 adds <c>IGameEnvironment</c> — region
    /// (SEA/JP/Unknown) + installed game version, detected once at boot from
    /// install markers with a framework-config override; additive, binary-compatible
    /// with plugins built against ≤1.11.0.
    /// 1.11.0 consolidates the portraits/replay line: IDungeonState
    /// (settlement + outcome + achieved score), IEntityTransforms (live entity transforms for
    /// position/replay capture), IEntityDetail.RefreshSocialSnapshot (self social-data refresh),
    /// IGameDataWorld.GetMonsterByEntity, SocialSnapshot.MasterScore, GearInstance.BreakThroughTime,
    /// skill-phase CombatEvents — all additive (new services / init-props / defaulted params),
    /// binary-compatible with plugins built against 1.10.0.
    /// 1.10.0 adds additive window-framework support behind the CooldownBar
    /// overlay: <c>WindowSpec.BackgroundOpacity</c> (poll-diffed backdrop on the borderless root that
    /// expands on height resize), <c>ColumnElement.Padding</c>, <c>RowElement.Justify</c> +
    /// <c>RowJustify</c> (with a compat overload), <c>BackdropElement</c>, <c>VirtualListElement.ResetScroll</c>,
    /// and <c>CooldownTileElement.OnClick</c> — all init-props / new records / defaulted params, so
    /// binary-compatible. Infrastructure: atomic game-asset icon rebind via a <c>WindowToken</c> binding (no
    /// scroll blink), buff icons as atlas Sprites, a <c>ConditionalElement</c> flex clamp, and a VirtualList
    /// viewport inset. (#32)
    /// 1.9.1 is a fix: <c>PandaMenuStateProbe</c> now also detects NPC
    /// dialogue, loading screens, the dungeon-enter confirm popup (<c>team_copy_popup</c> on
    /// <c>UILayerFuncPopup</c>), the line-selector panel, and story cutscenes as full-screen menu
    /// states, so <c>AutoHideBehindGameMenus</c> windows hide in all those cases.
    /// 1.9.0 adds <c>IWindowControl.BringToFront()</c> (a <c>ZFront</c> counter
    /// that sorts above category so explicit fronting works cross-category, with a pending flag so
    /// <c>SetVisible(true)</c> + <c>BringToFront()</c> works on a still-hidden window), a front-window
    /// interaction pass-through guard, and a restyled dropdown item to match <c>SelectableElement</c>.
    /// 1.8.0 adds <c>DropdownElement</c> — a reusable compact dropdown (trigger
    /// caption + ▾ that opens a themed floating option list above the window's scroll clip; dismiss on pick,
    /// outside-click, or Escape). The Settings → Performance per-plugin <b>Self-rate</b> control now uses it
    /// in place of the click-to-cycle button. 1.7.1 was a binary-compatibility hotfix: <c>SliderElement</c>'s
    /// <c>Width</c>/<c>HandleSize</c> moved off the record primary constructor (added in 1.7.0, which
    /// broke the old positional ctor) to init-only properties, so plugins compiled against ≤1.6.0
    /// (e.g. AutoFishing) load again. 1.7.0 adds <b>per-plugin &amp; dynamic update-rate control</b>:
    /// each plugin's <c>IFramework.Update</c> ticks at its own rate (user-configurable in
    /// Settings → Performance), and a plugin may temporarily ramp its own rate via
    /// <c>IFramework.RequestUpdateRate</c> (returns an <c>IUpdateRateScope</c>), gated by a
    /// per-plugin user permission. The framework tick became a single variable-speed clock at
    /// <c>max(global, all active rates)</c>, with the Lua-bridge probe drains riding it so RPC
    /// latency falls with the rate. Also adds <c>SliderElement.Width</c>/<c>HandleSize</c> and
    /// honors <c>ToggleElement.Enabled</c>. 1.6.0 adds <c>IExchange</c> (player Trading-Center
    /// query + buy via the game's own trade flow, exposed as <c>IPluginServices.Market</c>)
    /// and the extensible <c>INotifications.Create()</c> toast builder (custom-icon support).
    /// 1.5.0 added team-voice mic status + dungeon
    /// ready-check on the meter row (<c>IPartyEvents</c>/<c>IPartyRoster</c>) plus
    /// the click-away popup / <c>PanelElement</c> / z-ordering UI primitives. 1.4.2
    /// was a hotfix for non-ASCII (e.g. Thai) text input truncated in uGUI fields
    /// (onValidateInput → onValueChanged); 1.4.1 scoped the rail-button template
    /// lookup (periodic freeze); 1.4.0 added <c>IWindowControl.SetVisiblePersist</c>
    /// plus the native-UI grab-box / cutscene-reposition fixes.
    /// </summary>
    public const string Value = "2.44.1";
}
