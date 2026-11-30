using System;
using System.Collections.Generic;
using Stellar.Application.Abstractions;
namespace Stellar.Infrastructure.Game;

/// <summary>
/// Per-person hides (<c>IPersonVisibility</c>, framework 2.37.0) on the SAME private visibility source as the group hides,
/// so the two never fight: a player's body is hidden while their group is hidden OR the person rule hides them, through
/// the one <c>_bodies</c> ledger (<see cref="Step"/>); NPCs, which the group pass never sees, get their own ledger. The
/// private bit is never cleared by the game, so nothing needs re-asserting on a timer: a person who leaves view and comes
/// back is a NEW entity, caught by the entity-added hook (<see cref="OnPersonAdded"/>), with a 1 Hz count check as the
/// backstop (<see cref="TickPeople"/>: two counts, a pass only when one changed).
/// <para>Passes: show-only walks every character and NPC (the game's lists, allocating — only on a change, never per
/// tick); the hide list is keyed lookups of the listed people plus whoever this rule still hides (no walk). Monsters and
/// every other entity kind are never touched. Main thread.</para>
/// </summary>
internal sealed partial class GameCharacterHides : IPersonHideBackend
{
    private const long PeopleCheckMs = 1000;

    private PersonHideRequest _people = PersonHideRequest.None;
    private readonly CharacterHideLedger _npcBodies = new();
    // Hidden RIGHT NOW by the person rule (players and NPCs, a write that succeeded): HiddenNow, and who a later request
    // must show back.
    private readonly HashSet<long> _personHidden = new();
    private readonly HashSet<long> _peoplePresent = new();
    private readonly List<long> _peopleIds = new();
    private readonly List<long> _peopleScratch = new();
    private bool _peopleDirty;
    private int _reportedHiddenNow;
    private long _nextPeopleCheckMs;
    private int _seenEntities = -1, _seenChars = -1;

    public int HiddenNow => _personHidden.Count;

    public event Action? HiddenNowChanged;

    public void Apply(PersonHideRequest request)
    {
        _people = request;
        if (request.Active) EnsureHooks();
        PeoplePass("request");
    }

    /// <summary>Called every framework tick: one field read unless people are hidden, then two counts once a second and a
    /// pass only when the game's entity or character count moved (someone came or went).</summary>
    public void TickPeople(long nowMs)
    {
        if (!_people.Active && _personHidden.Count == 0) return;
        if (nowMs < _nextPeopleCheckMs) return;
        _nextPeopleCheckMs = nowMs + PeopleCheckMs;
        int entities = _entities.EntityCount(), chars = _entities.CharCount();
        if (entities == _seenEntities && chars == _seenChars) return;
        PeoplePass("count changed");
    }

    private void PeoplePass(string why)
    {
        if ((_people.Active || _personHidden.Count > 0) && Resolve())
        {
            var local = _entities.PlayerUuid();
            if (_people.ShowOnly) StepEveryone(local);
            else StepListed(local);
            _seenEntities = _entities.EntityCount();
            _seenChars = _entities.CharCount();
            OnPeoplePass(why);
        }
        NotifyHiddenNow();
    }

    // Show-only: every character (you included) and every NPC the game lists; whoever is gone is forgotten.
    private void StepEveryone(long local)
    {
        _peoplePresent.Clear();
        _entities.CharIds(_peopleIds);
        foreach (var charId in _peopleIds)
            if (_entities.CharEntity(charId) is { } e) StepPerson(e, _entities.Uuid(e), isPlayer: true, local);
        if (_entities.LocalEntity() is { } me && !_peoplePresent.Contains(local)) StepPerson(me, local, isPlayer: true, local);
        _entities.EntityUuids(_peopleIds);
        foreach (var uuid in _peopleIds)
        {
            if (IsPlayerUuid(uuid) || _entities.EntityByUuid(uuid) is not { } e) continue;
            if (_entities.FastEntType(e) == FreezeKinds.Npc) StepPerson(e, uuid, isPlayer: false, local);
        }
        ForgetGone(_peoplePresent);
    }

    // The hide list: the listed people and whoever this rule still hides, by key (no walk). Gone = forgotten.
    private void StepListed(long local)
    {
        _peopleScratch.Clear();
        _peopleScratch.AddRange(_people.Listed);
        foreach (var uuid in _personHidden)
            if (!_people.Hides(uuid)) _peopleScratch.Add(uuid);
        _peoplePresent.Clear();
        foreach (var uuid in _peopleScratch)
        {
            if (_entities.EntityByUuid(uuid) is not { } e) continue;
            var isPlayer = IsPlayerUuid(uuid);
            if (!isPlayer && _entities.FastEntType(e) != FreezeKinds.Npc) continue;   // never a monster or a scene object
            StepPerson(e, uuid, isPlayer, local);
        }
        foreach (var uuid in _peopleScratch)
            if (!_peoplePresent.Contains(uuid)) Forget(uuid);
    }

    private void StepPerson(object entity, long uuid, bool isPlayer, long local)
    {
        _peoplePresent.Add(uuid);
        if (isPlayer) Step(entity, uuid, RelationOf(entity, uuid, local));
        else StepBody(_npcBodies, entity, uuid, byGroup: false);
    }

    /// <summary>The entity-added hook's person step: only a player or an NPC the person rule hides (or still holds).</summary>
    private void OnPersonAdded(object entity, long uuid, bool isPlayer)
    {
        if (!_people.Active || !(_people.Hides(uuid) || _personHidden.Contains(uuid))) return;
        if (!isPlayer && _entities.FastEntType(entity) != FreezeKinds.Npc) return;
        if (!Resolve()) return;
        if (isPlayer) Step(entity, uuid, RelationOf(entity, uuid, _entities.PlayerUuid()));
        else StepBody(_npcBodies, entity, uuid, byGroup: false);
        NotifyHiddenNow();
    }

    // One body write per change. A person hide also hides their summons and Spirit Echo (withSummon); a show always
    // clears them too. Leaving the person rule while a group still hides the player: show (summons too), then hide the
    // body alone, so their pet goes back to its own switch.
    private void StepBody(CharacterHideLedger ledger, object entity, long uuid, bool byGroup)
    {
        var byPerson = _people.Hides(uuid);
        var wasPerson = _personHidden.Contains(uuid);
        if (ledger.Step(uuid, byGroup || byPerson) is { } hide)
        {
            var ok = !hide ? SetBodyHidden(entity, false, withSummon: true)
                : wasPerson && !byPerson ? SetBodyHidden(entity, false, withSummon: true) && SetBodyHidden(entity, true)
                : SetBodyHidden(entity, true, withSummon: byPerson);
            if (!ok) ledger.Failed(uuid, hide);
        }
        if (byPerson && ledger.Holds(uuid)) _personHidden.Add(uuid);
        else _personHidden.Remove(uuid);
    }

    private void ForgetGone(HashSet<long> present)
    {
        _peopleScratch.Clear();
        foreach (var uuid in _personHidden)
            if (!present.Contains(uuid)) _peopleScratch.Add(uuid);
        foreach (var uuid in _peopleScratch) Forget(uuid);
        _npcBodies.Prune(present);
        _bodies.Prune(present);   // every character was walked: whoever is not listed left view
    }

    // Left view: nothing to show back (a returning person is a new entity, re-hidden on arrival).
    private void Forget(long uuid)
    {
        _personHidden.Remove(uuid);
        _npcBodies.Step(uuid, false);
    }

    /// <summary>The group pass saw every character: forget the person-hidden PLAYERS it no longer lists (NPCs are left to
    /// the people passes).</summary>
    private void PrunePeoplePlayers(HashSet<long> presentChars)
    {
        if (_personHidden.Count == 0) return;
        _peopleScratch.Clear();
        foreach (var uuid in _personHidden)
            if (IsPlayerUuid(uuid) && !presentChars.Contains(uuid)) _peopleScratch.Add(uuid);
        foreach (var uuid in _peopleScratch) _personHidden.Remove(uuid);
        NotifyHiddenNow();
    }

    private void NotifyHiddenNow()
    {
        if (_personHidden.Count == _reportedHiddenNow) return;
        _reportedHiddenNow = _personHidden.Count;
        try { HiddenNowChanged?.Invoke(); }
        catch (Exception ex) { WarnOnce("people:changed", "a person-hide count handler threw: " + ex.Message); }
    }

    partial void OnPeoplePass(string why);
}
