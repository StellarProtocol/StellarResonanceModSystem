namespace Stellar.Infrastructure.Game.Summons;

/// <summary>
/// The Lua side of <c>ISummons</c> (2.38.0), ported from Photo Studio's proven Motion Studio "Clone player"
/// (MotionStudio.GhostLua.cs, in-game validated 2026-11-18). Two READ requests to the server and nothing else — no chat,
/// no friend request, nothing sent to the player:
/// <list type="bullet">
/// <item><b>find</b> <c>Z.VMMgr.GetVM('friends_main').SearchFriend(text, token)</c> (friends_main_vm.lua:177, the friend
/// window's search) → per match #i, name, charId, showId (the UID on name cards), profession id + localized class name
/// (<c>ProfessionSystemTableMgr.GetRow(id, true)</c>, true = no error log for a missing row), level, and the portrait picks.
/// The game's search CD (<c>Z.Global.Chat_RECFriendsListRefreshCD</c>) is honoured AND set — friend_main_data's
/// LastSearchTime plus our own copy — so neither we nor the friend window can search inside it; the answer carries its
/// length.</item>
/// <item><b>fetch</b> <c>Z.VMMgr.GetVM('social').AsyncGetSocialData(0, charId, token)</c> (mask 0 = all; stateless, its own
/// cancel token per call → several in flight are safe) then <c>Z.ModelManager:GenModelByLuaSocialData(socialData)</c> — the
/// investigation-clue window's recipe. Each fetch parks its answer in its OWN keyed globals (<c>__stFwSumRes&lt;n&gt;</c> /
/// <c>__stFwSumModel&lt;n&gt;</c>, n never reused), so a late answer can never be read as a newer request.</item>
/// <item><b>portrait</b> <c>snapshot_vm.AsyncGetHttpPortraitIdByAvatarInfo(charId, socialData, cb)</c> — a CDN picture
/// download from the url in the search reply, no game-server request; the callback is a LUA function that parks the id.</item>
/// </list>
/// No Lua → C# callback anywhere (they crash this game — Lua-Injection-from-CSharp.md): every answer is a global polled
/// from C#. Functions are compiled ONCE into rawset globals (the game's <c>_G.__newindex</c> drops plain global writes) and
/// each call is a one-line DoString. Single-quoted Lua only; no statement starts with '('.
/// </summary>
internal static class SummonLua
{
    /// <summary>Set by the chunk; bump the number when the chunk changes so a reloaded framework recompiles.</summary>
    public const string Flag = "__stFwSumLua3";
    public const string FindResult = "__stFwSumFindRes";

    public static string FetchResult(long n) => "__stFwSumRes" + n.ToString(System.Globalization.CultureInfo.InvariantCulture);
    public static string FetchModel(long n) => "__stFwSumModel" + n.ToString(System.Globalization.CultureInfo.InvariantCulture);
    public static string FetchPortrait(long n) => "__stFwSumAvF" + n.ToString(System.Globalization.CultureInfo.InvariantCulture);
    public static string PortraitResult(long search, int index) =>
        "__stFwSumAv" + search.ToString(System.Globalization.CultureInfo.InvariantCulture) + "_" +
        index.ToString(System.Globalization.CultureInfo.InvariantCulture);

    public const string Chunk = FindChunk + FetchChunk + PortraitChunk + "rawset(_G, '" + Flag + "', true)\n";

    // One match line: #i, name, charId, showId, profession id, class name, level, avatarId, url, version, model id,
    // image path, default texture id, custom photo (1/0) — tab-separated; tabs / line breaks in text replaced.
    private const string FindChunk = @"
rawset(_G, '__stFwSumLine', function(i, cid, sd, tbl)
  local av, url, ver, mid, img, dtex, cust = -1, '', '', 0, '', 0, 0
  pcall(function()
    local snap, svm, swv = Z.VMMgr.GetVM('snapshot'), Z.VMMgr.GetVM('social'), Z.VMMgr.GetVM('switch')
    mid = svm.GetModelId(sd) or 0
    local on = swv.CheckFuncSwitch(E.FunctionID.DisplayCustomHeadPhoto)
    local ai = sd.avatarInfo
    if ai then
      av = ai.avatarId or -1
      local pr = ai.profile
      if pr then
        url = tostring(pr.url or '')
        ver = tostring(pr.verify and pr.verify.version or '')
      end
    end
    if ai and av ~= 0 and av ~= 1 then
      img = snap.GetConfigHeadProtrait(av) or ''
    else
      local p = snap.GetInternalHeadPortrait(cid, mid)
      if on and type(p) == 'number' then dtex = p
      elseif type(p) == 'string' then img = p
      else img = snap.GetModelHeadPortrait(mid) or '' end
      if img == '' and dtex == 0 then img = snap.GetModelHeadPortrait(mid) or '' end
      if ai and on and url ~= '' then cust = 1 end
    end
  end)
  local b = sd.basicData or {}
  local p = sd.professionData
  local pid = p and p.professionId
  local pname = ''
  if tbl and pid then
    local okr, row = pcall(tbl.GetRow, pid, true)
    if okr and row and row.Name then pname = tostring(row.Name) end
  end
  local name = string.gsub(tostring(b.name), '[\t\n]', ' ')
  return table.concat({ tostring(i), name, tostring(cid), tostring(b.showId), tostring(pid),
    (string.gsub(pname, '[\t\n]', ' ')), tostring(b.level), tostring(av), (string.gsub(url, '[\t\n]', '')),
    (string.gsub(ver, '[\t\n]', '')), tostring(mid), (string.gsub(tostring(img), '[\t\n]', '')), tostring(dtex),
    tostring(cust) }, '\t')
end)
rawset(_G, '__stFwSumProfTbl', function()
  local tbl = nil
  pcall(function() tbl = Z.TableMgr.GetTable('ProfessionSystemTableMgr') end)
  return tbl
end)
rawset(_G, '__stFwSumFindName', function(q)
  local ok, err = pcall(function()
    local now = Time.time
    local data = Z.DataMgr.Get('friend_main_data')
    local nextAt = rawget(_G, '__stFwSumFindNext') or 0
    if data and data.GetLastSearchTime then
      local g = data:GetLastSearchTime()
      if g and g > nextAt then nextAt = g end
    end
    if nextAt > now then
      rawset(_G, '__stFwSumFindRes', string.format('CD %.1f', nextAt - now))
      return
    end
    local cd = Z.Global.Chat_RECFriendsListRefreshCD or 10
    rawset(_G, '__stFwSumFindNext', now + cd)
    if data and data.SetLastSearchTime then data:SetLastSearchTime(now + cd) end
    Z.CoroUtil.create_coro_xpcall(function()
      local cs = Z.CancelSource.Rent()
      local ret = Z.VMMgr.GetVM('friends_main').SearchFriend(q, cs:CreateToken())
      cs:Recycle()
      if not ret then rawset(_G, '__stFwSumFindRes', 'ERR no reply') return end
      if ret.errCode ~= 0 then rawset(_G, '__stFwSumFindRes', 'ERR errCode=' .. tostring(ret.errCode)) return end
      local tbl = __stFwSumProfTbl()
      local out, found, sds = {}, {}, {}
      for _, v in ipairs(ret.data or {}) do
        if v.charId ~= 0 then
          found[#found + 1] = v.charId
          sds[#found] = v.socialData
          out[#out + 1] = __stFwSumLine(#found, v.charId, v.socialData or {}, tbl)
        end
      end
      rawset(_G, '__stFwSumFound', found)
      rawset(_G, '__stFwSumFoundSd', sds)
      rawset(_G, '__stFwSumFindRes', 'OK ' .. #found .. ' ' .. string.format('%.1f', cd) ..
        (#out > 0 and ('\n' .. table.concat(out, '\n')) or ''))
    end, function(e) rawset(_G, '__stFwSumFindRes', 'ERR ' .. tostring(e)) end)()
  end)
  if not ok then rawset(_G, '__stFwSumFindRes', 'ERR ' .. tostring(err)) end
end)
rawset(_G, '__stFwSumFind', function(q)
  rawset(_G, '__stFwSumFindRes', nil)
  local t = string.match(q, '^%s*(%d+)%s*$')
  local uid = t and #t <= 15 and tonumber(t) or nil
  if not uid or uid <= 0 or uid >= 9007199254740992 then __stFwSumFindName(q) return end
  local ok = pcall(function()
    Z.CoroUtil.create_coro_xpcall(function()
      local cs = Z.CancelSource.Rent()
      local sd = Z.VMMgr.GetVM('social').AsyncGetSocialData(0, uid, cs:CreateToken(), true)
      cs:Recycle()
      local b = sd and sd.basicData
      if not b or tonumber(b.showId) ~= uid then __stFwSumFindName(q) return end
      local cid = sd.charId
      if not cid or cid == 0 then cid = uid end
      rawset(_G, '__stFwSumFound', { cid })
      rawset(_G, '__stFwSumFoundSd', { sd })
      rawset(_G, '__stFwSumFindRes', 'OK 1 0.0\n' .. __stFwSumLine(1, cid, sd, __stFwSumProfTbl()))
    end, function(e) __stFwSumFindName(q) end)()
  end)
  if not ok then __stFwSumFindName(q) end
end)
";

    // Answer: 'OK\t<gender 1|2>\t<name>\t<image path>\t<default texture id>\t<custom 1|0>' with the model parked in mk, or
    // 'ERR …'. The portrait pick is the search's (same setHeadImageBySocialData recipe, 2.38.0 — ISummoned.Portrait); a
    // custom photo starts its CDN download at once in its own coroutine, the native texture id parked in pk ('0' = none).
    private const string FetchChunk = @"
rawset(_G, '__stFwSumFetch', function(cid, rk, mk, pk)
  rawset(_G, rk, nil)
  rawset(_G, mk, nil)
  rawset(_G, pk, nil)
  local ok, err = pcall(function()
    Z.CoroUtil.create_coro_xpcall(function()
      local cs = Z.CancelSource.Rent()
      local sd = Z.VMMgr.GetVM('social').AsyncGetSocialData(0, cid, cs:CreateToken())
      cs:Recycle()
      if not sd then rawset(_G, rk, 'ERR no social data for ' .. tostring(cid)) return end
      local m = Z.ModelManager:GenModelByLuaSocialData(sd)
      if not m then rawset(_G, rk, 'ERR GenModelByLuaSocialData returned nil') return end
      rawset(_G, mk, m)
      local b = sd.basicData or {}
      local g = 2
      if b.gender == Z.PbEnum('EGender', 'GenderMale') then g = 1 end
      local img, dtex, cust = '', 0, 0
      pcall(function()
        local snap, svm, swv = Z.VMMgr.GetVM('snapshot'), Z.VMMgr.GetVM('social'), Z.VMMgr.GetVM('switch')
        local mid = svm.GetModelId(sd) or 0
        local on = swv.CheckFuncSwitch(E.FunctionID.DisplayCustomHeadPhoto)
        local ai = sd.avatarInfo
        local av, url = -1, ''
        if ai then
          av = ai.avatarId or -1
          if ai.profile then url = tostring(ai.profile.url or '') end
        end
        if ai and av ~= 0 and av ~= 1 then
          img = snap.GetConfigHeadProtrait(av) or ''
        else
          local p = snap.GetInternalHeadPortrait(cid, mid)
          if on and type(p) == 'number' then dtex = p
          elseif type(p) == 'string' then img = p
          else img = snap.GetModelHeadPortrait(mid) or '' end
          if img == '' and dtex == 0 then img = snap.GetModelHeadPortrait(mid) or '' end
          if ai and on and url ~= '' then cust = 1 end
        end
      end)
      if cust == 1 then
        Z.CoroUtil.create_coro_xpcall(function()
          Z.VMMgr.GetVM('snapshot').AsyncGetHttpPortraitIdByAvatarInfo(cid, sd, function(c, id) rawset(_G, pk, tostring(id or 0)) end)
        end, function(e) rawset(_G, pk, '0') end)()
      end
      rawset(_G, rk, 'OK\t' .. g .. '\t' .. (string.gsub(tostring(b.name), '[\t\n]', ' ')) .. '\t' ..
        (string.gsub(tostring(img), '[\t\n]', '')) .. '\t' .. tostring(dtex) .. '\t' .. tostring(cust))
    end, function(e) rawset(_G, rk, 'ERR ' .. tostring(e)) end)()
  end)
  if not ok then rawset(_G, rk, 'ERR ' .. tostring(err)) end
end)
rawset(_G, '__stFwSumDrop', function(mk)
  local m = rawget(_G, mk)
  rawset(_G, mk, nil)
  if m and Z.ModelManager then Z.ModelManager:RecycleModelByLua(m) end
end)
";

    // Answer in key: the native texture id ('0' = none / failed). A newer search replaces __stFwSumFoundSd, and an old
    // search's late callback then writes nothing.
    private const string PortraitChunk = @"
rawset(_G, '__stFwSumAvGet', function(i, key)
  local sds, f = rawget(_G, '__stFwSumFoundSd'), rawget(_G, '__stFwSumFound')
  local sd, cid = sds and sds[i], f and f[i]
  rawset(_G, key, nil)
  if not sd or not cid then rawset(_G, key, '0') return end
  Z.CoroUtil.create_coro_xpcall(function()
    Z.VMMgr.GetVM('snapshot').AsyncGetHttpPortraitIdByAvatarInfo(cid, sd, function(c, id)
      if rawget(_G, '__stFwSumFoundSd') == sds then rawset(_G, key, tostring(id or 0)) end
    end)
  end, function(e) if rawget(_G, '__stFwSumFoundSd') == sds then rawset(_G, key, '0') end end)()
end)
";
}
