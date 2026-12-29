using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The squad's shared knowledge, how it spreads, and what the squad does about it. Enemies report
/// what they see into the pool's inbox (KnowledgePool, which Intel owns and ticks); every Intel
/// Interval the inbox is merged into a new snapshot (Published) that all of them can read. The pool
/// is stale by design: between publishes it lags the truth by up to a second, so a fight Ruby has
/// left doesn't end the instant she is out of sight. Speech is the opposite: immediate, but it
/// travels the floor, not through walls. Sounds are heard here too: each one is flooded once, and
/// every enemy inside it reacts through the behaviour map. Only those who saw or heard a thing go to it; searchers
/// whose spots share an area share what is left of it to see (RoomSearches), and the fights are kept by the
/// FightBoard, which Intel ticks and forwards to, holding the numbers both read. Intel also
/// configures the stimulus bus with the stimulus rules while active. Without an active Intel, shots and hits go
/// nowhere and the bus warns once.
/// </summary>
// Runs before the enemies (order 0), so every member of a fight reads the board's decisions on the same frame.
[DefaultExecutionOrder(-20)]
public class Intel : MonoBehaviour
{
    [Tooltip("The shared stimulus numbers: loudness, notice and alarm speeds, how long an origin is remembered.")]
    [SerializeField] private StimulusRules _stimulusRules;
    [Tooltip("Seconds between publishes of the shared pool. Reports wait in the inbox until then, so the squad's picture is always a little out of date.")]
    [SerializeField, Min(0.05f)] private float _intelInterval = 1f;
    [Tooltip("How far a spoken report carries, in path metres from the speaker (round walls, not through them).")]
    [SerializeField, Min(0f)] private float _speechRange = 15f;
    [Tooltip("Which stimuli the squad reacts to and how. Without it enemies react to no stimulus.")]
    [SerializeField] private BehaviourMap _defaultMap;

    [Header("Searches")]
    [Tooltip("The circle a room search covers round its spot, in metres, when the spot is in no room: the open ground it reaches, stopping at room doorways. A spot inside a room covers that room whole instead. Searchers first walk to the spot (Search Start Radius) and spread out from there.")]
    [SerializeField, Min(1f)] private float _searchAreaRadius = 6f;
    [Tooltip("How near, in metres, a searcher must come to their search's spot (or, when it has no way in, to the ground they can reach nearest it) before they start clearing. Each walks to the source and spreads out from there, so a search reads as going to the problem and then working outward. Several arriving together count once they stall inside it, so they don't push at each other.")]
    [SerializeField, Min(0.5f)] private float _searchStartRadius = 2f;
    [Tooltip("The least time each searcher searches, in seconds, from when they reached the spot. They stand down once everything in the area has been seen and this has passed; until then one with nothing left to clear walks to spots across the area and sweeps them again. No time cap cuts a search short. A gunshot in the area makes all of it unseen again and starts their time over.")]
    [SerializeField, Min(0f)] private float _searchMinimumTime = 5f;

    [Header("Fights")]
    [Tooltip("How far round the place Ruby ducks behind cover a fight holds as her hiding place (the pocket), in path metres from where she vanished: the ground within it that no member can see, joined to that place. It is also how near where she went down a sighting must be for a hold, and how near a noise of hers that places her counts as near (the same room counts too): a near noise sends the check in at once; a farther one, in another room, means she has left and the hold ends.")]
    [SerializeField, Min(0.5f)] private float _pocketReach = 3f;
    [Tooltip("For walls and doorways only: behind an object (a crate, pillar or counter) she always hid, and they hold. Round a wall a fight holds only where Ruby hid, not where she ran on: moving when she vanished, with her heading within this many degrees of hidden ground that runs on past Pocket Reach, she ran on, and they cover the ways out instead of holding a corner she ran past. Behind a crate against a wall the hidden ground ahead of her ends, so she hid.")]
    [SerializeField, Range(0f, 90f)] private float _runOnAngle = 45f;
    [Tooltip("The longest a hold waits, in seconds, before one of them checks: once nobody in the fight has seen Ruby for this long, the holder with the shortest walk goes to look where she went down, slowly, and the hold waits on them. Nothing there, and they all search. Usually the check goes in sooner, once everyone holding has closed in (see Close In Beat); this is the cap for a close-in that takes long. Only seeing her counts, and that ends the hold; a noise of hers near the hold starts the check at once instead (see Pocket Reach), and none restarts the count.")]
    [SerializeField, Min(0.5f)] private float _holdTime = 5f;
    [Tooltip("Seconds after the last holder stops closing in (at their gun's Min Distance, behind a mate, or where their walk ended) before the one with the shortest walk goes in to check. A beat to take in the corner, not a wait: holders already close stood on the spot for the whole of Hold Time without it.")]
    [SerializeField, Min(0f)] private float _closeInBeat = 1f;

    [Header("Debug")]
    [Tooltip("Draw how far each sound carried: the cells it reached, shaded by distance, against the plain circle its loudness would cover with no walls. Gizmos must be on.")]
    [SerializeField] private bool _showSoundRange;
    [Tooltip("Seconds a sound's reach stays on screen, fading out.")]
    [SerializeField, Min(0.5f)] private float _soundTrailTime = 3f;

    // One sound's reach, copied out of the grid's scratch field the moment it was made.
    private class SoundMark
    {
        public StimulusKind Kind;
        public Vector3 Position;
        public float Loudness;
        public float Time;
        public readonly List<Vector3> Cells = new();
        public readonly List<float> Metres = new();
    }

    private const int MaxSoundMarks = 8;
    private readonly List<SoundMark> _soundMarks = new();

    private readonly List<EnemyController> _enemies = new();
    // The shared pool: inbox, publish clock and the published snapshot. Intel ticks it and forwards to it.
    private readonly KnowledgePool _pool = new();
    // One reach per use, each with warn-once sets of its own. Each enemy warns once about a setup
    // problem, however often they speak or are spoken to; a sound that nobody can hear warns once per
    // source object, not once per shot.
    private readonly FloorReach _speech = new();
    private readonly FloorReach _sound = new();

    // The fights: the board owns them, Intel ticks it and forwards to it.
    private FightBoard _fights;
    // The placed rooms, found once in Awake: they don't move at runtime.
    private RoomIndex _roomIndex;
    // The room searches going on now, shared by place (RoomSearches). Built in Start with the room index it reads.
    private RoomSearches _roomSearches;
    private readonly List<EnemyController> _listeners = new();
    private bool _telling;   // Hear is walking _listeners: a nested Hear must use a list of its own
    private readonly List<EnemyController> _hearers = new();
    private bool _saying;    // Say is walking _hearers: a nested Say must use a list of its own

    /// <summary>The pool as of the last publish. A new object each time, so one in hand never changes.</summary>
    public IntelSnapshot Published => _pool.Published;

    public float IntelInterval => _intelInterval;
    public float SpeechRange => _speechRange;
    public StimulusRules Rules => _stimulusRules;
    public float SearchAreaRadius => _searchAreaRadius;
    public float SearchStartRadius => _searchStartRadius;
    public float SearchMinimumTime => _searchMinimumTime;
    public float PocketReach => _pocketReach;
    public float RunOnAngle => _runOnAngle;
    public float HoldTime => _holdTime;
    public float CloseInBeat => _closeInBeat;

    /// <summary>
    /// The row for a kind at a point. False when no map has one (the default map warns once about a
    /// missing row; a missing default map was reported at enable). In order:
    /// 1. A mask, only for a heard stimulus: a room on the point's floor whose map has a Mask Radius,
    ///    with the point outside it but within that radius (a straight line, through walls, never to
    ///    another floor), wins when its own row for the kind applies and is Ignore. Sight is never
    ///    masked, because only hearing passes heard.
    /// 2. The rooms: from the smallest holding the point out through Parent, the first map whose own
    ///    row applies. A room with no map, or no row for the kind, leaves it to the room around it.
    /// 3. The default map. Lookups scan short lists and allocate nothing.
    /// </summary>
    public bool TryGetRow(Vector3 point, StimulusKind kind, bool heard, out BehaviourMap.Row row)
    {
        if (heard)
        {
            PathGrid floor = PathGrid.At(point);
            if (floor != null)
            {
                IReadOnlyList<Room> rooms = _roomIndex.Rooms;
                for (int i = 0; i < rooms.Count; i++)
                {
                    Room room = rooms[i];
                    if (room.Floor != floor || room.Map == null || room.Map.MaskRadius <= 0f) continue;
                    float outside = room.DistanceOutside(point);
                    if (outside <= 0f || outside > room.Map.MaskRadius) continue;
                    if (Applies(room, kind, out BehaviourMap.Row masked) && masked.Response == StimulusResponse.Ignore)
                    {
                        row = masked;
                        return true;
                    }
                }
            }
        }

        for (Room room = _roomIndex.SmallestAt(point); room != null; room = room.Parent)
            if (Applies(room, kind, out row)) return true;

        if (_defaultMap == null)
        {
            row = default;
            return false;
        }
        return _defaultMap.TryGetRow(kind, out row);
    }

    // A room's own row for the kind, when it has a map, a row, and the row isn't held back for use. A
    // practice shot marks the shooter's room and every room around it in use (Room.NotePractice), so an
    // Only While In Use row on an enclosing range room applies too (RangeSpot.CheckMasking walks the same way).
    private static bool Applies(Room room, StimulusKind kind, out BehaviourMap.Row row)
    {
        row = default;
        if (room.Map == null || !room.Map.TryGetOwnRow(kind, out row)) return false;
        return !row.OnlyWhileInUse || room.InUse;
    }

    // A start circle as big as the area would count a member as arrived wherever they stand in it, which
    // defeats walking to the source and spreading out from there. A warning and not a clamp: the values are
    // the designer's, and a quiet change would hide which one they got wrong.
    private void OnValidate()
    {
        if (_searchStartRadius >= _searchAreaRadius)
            Debug.LogWarning($"{name}: Search Start Radius ({_searchStartRadius:0.#} m) is at least Search Area Radius ({_searchAreaRadius:0.#} m), so searchers would count as arrived anywhere in the area instead of walking to the source and spreading out from there. Keep it well under the area's radius (about 2 m).", this);
    }

    // Built here and not in a field initialiser, because the fight board needs this Intel. Awake runs
    // before anything can reach it: the enemies find Intel in Start, Update and the bus's Hear
    // (subscribed in OnEnable) both follow Awake, and Intel's order of -20 puts its Awake first anyway.
    private void Awake()
    {
        _fights = new FightBoard(this);
    }

    // The room index asks each floor's grid what it covers, which a grid answers only once baked. The grids bake in
    // their Start, at an earlier order (-40) than Intel's, and the enemies, who read rooms, start after Intel.
    private void Start()
    {
        _roomIndex = new RoomIndex(this);
        _roomSearches = new RoomSearches(LeafRoomAt, this);
    }

    /// <summary>Whether Awake has built the room index, so a Room enabled later can tell it was missed.</summary>
    public bool HasRoomIndex => _roomIndex != null;

    /// <summary>The placed rooms that stand on a floor, smallest first (see RoomIndex).</summary>
    public IReadOnlyList<Room> Rooms => _roomIndex.Rooms;

    /// <summary>
    /// The smallest room holding the point, or null (see RoomIndex.SmallestAt). With no index yet (Start hasn't run) it is
    /// null too, warned once, so the caller's room test quietly missing is not mistaken for "in no room".
    /// </summary>
    public Room RoomAt(Vector3 point)
    {
        if (_roomIndex != null) return _roomIndex.SmallestAt(point);
        if (!_warnedNoRoomIndex)
        {
            _warnedNoRoomIndex = true;
            Debug.LogWarning("Intel.RoomAt asked before the room index was built (Start hasn't run): no room is known, so callers judge by distance alone.", this);
        }
        return null;
    }

    private bool _warnedNoRoomIndex;

    /// <summary>The room at the point if it holds no rooms, else null (see RoomIndex.LeafAt).</summary>
    public Room LeafRoomAt(Vector3 point) => _roomIndex.LeafAt(point);

    // Enable and disable rather than Awake and destroy, so switching the component off also
    // silences the bus instead of leaving stale rules behind.
    private void OnEnable()
    {
        if (_defaultMap == null)
            Debug.LogError($"{name}: Intel has no Default Map — officers react to no sound, moving body, corpse or loose gun. Assign a Behaviour Map asset.", this);
        else if (_defaultMap.HasInUseRows || _defaultMap.MaskRadius > 0f)
            Debug.LogWarning($"{name}: the Default Map '{_defaultMap.name}' has Only While In Use rows or a Mask Radius above 0. They only take effect on a room's map: the default map has no room to be in use or to mask around.", _defaultMap);

        Stimuli.Emitted += Hear;

        if (_stimulusRules == null)
        {
            Debug.LogError($"{name}: Intel has no Stimulus Rules — shots, hits and thrown bodies make no stimuli.", this);
            return;
        }
        Stimuli.Configure(_stimulusRules);
    }

    private void OnDisable()
    {
        Stimuli.Emitted -= Hear;
        Stimuli.Configure(null);
    }

    private void Update()
    {
        _fights.Advance();
        _pool.Tick(_intelInterval, this);
    }

    public void Register(EnemyController enemy)
    {
        if (!_enemies.Contains(enemy)) _enemies.Add(enemy);
    }

    public void Unregister(EnemyController enemy) => _enemies.Remove(enemy);

    /// <summary>Every registered enemy, alive or dead. Read by index, never enumerated, so a scan allocates nothing.</summary>
    public IReadOnlyList<EnemyController> Enemies => _enemies;

    /// <summary>Drops a sighting in the inbox. It reaches everyone at the next publish; the newest report wins.</summary>
    public void Report(RubyFact fact, EnemyController reporter) => _pool.Report(fact, reporter);

    /// <summary>
    /// A spoken report: every other living enemy within Speech Range along the floor learns it at
    /// once, as Told, and it goes in the inbox too. It carries as a sound does (Hear): in path
    /// metres on the speaker's floor, so a shout doesn't carry through a wall to the room behind it,
    /// however near. It is also **word of mouth**: an enemy who sees Ruby recruits everyone who hears
    /// them, whatever they were doing, so each one is alerted into Aggro (not the grabbed,
    /// ragdolling or dead, which Alert refuses). Piece 6 will cap how many of them fight; until then
    /// everyone told joins.
    /// </summary>
    public void Say(EnemyController speaker, RubyFact fact)
    {
        Report(fact, speaker);

        FloorReach.Status status = _speech.Begin(speaker.transform.position, _speechRange);
        if (status == FloorReach.Status.NoGrid)
        {
            if (_speech.FirstNoGrid(speaker))
                Debug.LogWarning($"{speaker.name} is on no PathGrid, so nobody hears them: speech travels along the floor, which needs a grid.", speaker);
            return;
        }
        if (status == FloorReach.Status.NoReach)
        {
            // Mirrors Hear: no walkable ground within reach of the speaker is a setup problem, not silence.
            if (_speech.FirstNoReach(speaker))
                Debug.LogWarning($"{speaker.name}'s speech reaches no one: no walkable ground is within reach of where they stand (against a blocked cell?).", speaker);
            return;
        }
        RubyFact told = fact.WithSource(Knowledge.Told);
        // Collected first, while the scratch field is intact, and told afterwards, as Hear does:
        // Alert is safe today only because nothing on its path floods, and a later change that made it
        // (a recruit, say) would otherwise overwrite the field mid-read and silently drop hearers.
        bool nested = _saying;
        List<EnemyController> hearers = nested ? new List<EnemyController>() : _hearers;
        hearers.Clear();
        foreach (EnemyController listener in _enemies)
        {
            if (listener == speaker || listener.Health.IsDead) continue;
            // Another floor is out of range: floors are independent by design, so they simply don't hear.
            FloorReach.Standing standing = _speech.Measure(listener, _speechRange, out _);
            if (standing == FloorReach.Standing.OffGrid)
            {
                if (_speech.FirstOffGrid(listener))
                    Debug.LogWarning($"{listener.name} is on no PathGrid, so they can't hear speech.", listener);
                continue;
            }
            if (standing == FloorReach.Standing.InRange) hearers.Add(listener);
        }
        _speech.End("speech", speaker);

        int heard = hearers.Count;
        int joined = 0;
        if (!nested) _saying = true;
        try
        {
            for (int i = 0; i < hearers.Count; i++)
            {
                hearers[i].Memory.Learn(told);
                if (hearers[i].Alert($"told by {speaker.name} where Ruby is")) joined++;
            }
        }
        finally
        {
            if (!nested) _saying = false;
        }
        DebugLog.Info($"{speaker.name} calls out Ruby's position: {heard} heard, {joined} joined the fight.", speaker);
    }

    /// <summary>
    /// A sound carries as far as its Loudness, in path metres on its own floor. The flood is made
    /// once per sound and shared by every listener, so it must be read before anything else floods:
    /// FloodFrom hands back one scratch field that the next flood overwrites. Hearing no longer
    /// guarantees that: an enemy's reaction can recruit others, and recruiting floods. So the
    /// listeners are collected first, while the field is intact, and told afterwards.
    /// </summary>
    private void Hear(Stimulus stimulus)
    {
        if (stimulus.Loudness <= 0f) return;

        FloorReach.Status status = _sound.Begin(stimulus.Position, stimulus.Loudness);
        if (status == FloorReach.Status.NoGrid)
        {
            // Outside every grid, or above or below its height band: a setup problem, not silence,
            // and without a grid nobody hears it or learns where Ruby was.
            Object source = stimulus.Source != null ? stimulus.Source : this;
            if (_sound.FirstNoGrid(source))
                Debug.LogWarning($"{stimulus.Kind} at {stimulus.Position} (from {source.name}) is on no PathGrid, so no one hears it: sound travels along the floor, which needs a grid.", source);
            return;
        }
        if (status == FloorReach.Status.NoReach)
        {
            // Mirrors Say: no walkable ground within reach of the source is a setup problem, not silence. A sound on a
            // body gets down off it, so what's left is one inside a wall or on top of something fixed with no body.
            Object source = stimulus.Source != null ? stimulus.Source : this;
            if (_sound.FirstNoReach(source))
                Debug.LogWarning($"{source.name}'s {stimulus.Kind} reaches no one: no walkable ground is within reach of {stimulus.Position}, and it isn't on anything with a Rigidbody to carry it down to the floor (inside a wall, on top of something fixed, or off the floor?).", source);
            return;
        }
        if (_sound.Field.Carrier != null)
            DebugLog.Stimulus($"{stimulus.Kind} at {stimulus.Position} is on {_sound.Field.Carrier.name}: it carries from the floor all round it, the way down counted against its {stimulus.Loudness:0.#} m.", stimulus.Source);
        // Recording walks the whole grid, so it only happens while the overlay is on to show it.
        if (_showSoundRange) RecordSound(stimulus, _sound.Field);
        EnemyController sourceOwner = stimulus.Source != null ? stimulus.Source.GetComponentInParent<EnemyController>() : null;

        // A reaction that emits a sound of its own re-enters Hear while the outer call is still
        // walking its list, so a nested call gets a list of its own and never touches the shared one.
        bool nested = _telling;
        List<EnemyController> listeners = nested ? new List<EnemyController>() : _listeners;
        listeners.Clear();
        foreach (EnemyController listener in _enemies)
        {
            if (listener == sourceOwner || listener.Health.IsDead) continue;
            // Another floor is out of range: floors are independent by design, so they simply don't hear.
            FloorReach.Standing standing = _sound.Measure(listener, stimulus.Loudness, out _);
            if (standing == FloorReach.Standing.OffGrid)
            {
                if (_sound.FirstOffGrid(listener))
                    Debug.LogWarning($"{listener.name} is on no PathGrid, so they can't hear sounds.", listener);
                continue;
            }
            if (standing == FloorReach.Standing.InRange) listeners.Add(listener);
        }
        _sound.End($"a {stimulus.Kind} sound", stimulus.Source != null ? stimulus.Source : this);

        // Told afterwards, on the collected list: a reaction can recruit, and recruiting floods.
        if (!nested) _telling = true;
        try
        {
            for (int i = 0; i < listeners.Count; i++) listeners[i].Senses.Hear(stimulus);
        }
        finally
        {
            if (!nested) _telling = false;
        }
    }

    /// <summary>They search a room from `spot`: the live search whose area holds it, or a new one round it (see RoomSearches.Join).</summary>
    public RoomSearch JoinRoomSearch(EnemyController who, Vector3 spot) => _roomSearches.Join(who, spot, _searchAreaRadius);

    /// <summary>They are off their room search, if they were on one; it goes with its last searcher (see RoomSearches.Leave).</summary>
    public void LeaveRoomSearch(EnemyController who) => _roomSearches.Leave(who);

    /// <summary>They have gone to Aggro: they join the fight on their floor or start one (see FightBoard.Join).</summary>
    public Fight Join(EnemyController who) => _fights.Join(who);


    /// <summary>Whether anyone in the fight but them has Ruby in contact (see FightBoard.AnyInContact).</summary>
    public bool AnyInContact(Fight fight, EnemyController except) => _fights.AnyInContact(fight, except);

    private void RecordSound(Stimulus stimulus, FlowField reach)
    {
        SoundMark mark;
        if (_soundMarks.Count >= MaxSoundMarks)
        {
            mark = _soundMarks[0];
            _soundMarks.RemoveAt(0);
            mark.Cells.Clear();
            mark.Metres.Clear();
        }
        else mark = new SoundMark();

        mark.Kind = stimulus.Kind;
        mark.Position = stimulus.Position;
        mark.Loudness = stimulus.Loudness;
        mark.Time = Time.time;
        reach.CollectReached(mark.Cells, mark.Metres);
        _soundMarks.Add(mark);
    }

    // Cells a sound reached, brightest at the source and fading with distance, and the whole mark
    // fading with age. The plain circle beside it is what the same loudness would cover in open
    // air, so the gap between them is what the walls took.
    private void DrawSounds()
    {
        foreach (SoundMark mark in _soundMarks)
        {
            float age = Time.time - mark.Time;
            if (age > _soundTrailTime) continue;
            float fade = 1f - age / _soundTrailTime;

            var cell = new Vector3(0.45f, 0.02f, 0.45f);
            for (int i = 0; i < mark.Cells.Count; i++)
            {
                float reach = mark.Loudness > 0f ? mark.Metres[i] / mark.Loudness : 1f;
                Gizmos.color = new Color(1f, Mathf.Lerp(0.9f, 0.2f, reach), Mathf.Lerp(0.2f, 0.8f, reach), Mathf.Lerp(0.55f, 0.2f, reach) * fade);
                Gizmos.DrawCube(mark.Cells[i] + Vector3.up * 0.05f, cell);
            }

            Gizmos.color = new Color(1f, 1f, 1f, 0.6f * fade);
            DrawCircle(mark.Position, mark.Loudness);
#if UNITY_EDITOR
            UnityEditor.Handles.Label(mark.Position + Vector3.up * 1.2f, $"{mark.Kind} {mark.Loudness:0.#} m");
#endif
        }
    }

    private static void DrawCircle(Vector3 centre, float radius)
    {
        const int Segments = 48;
        Vector3 previous = centre + new Vector3(radius, 0.05f, 0f);
        for (int i = 1; i <= Segments; i++)
        {
            float angle = i * Mathf.PI * 2f / Segments;
            Vector3 next = centre + new Vector3(Mathf.Cos(angle) * radius, 0.05f, Mathf.Sin(angle) * radius);
            Gizmos.DrawLine(previous, next);
            previous = next;
        }
    }

    // The fights and the room searches going on. Only while Intel is selected, so a crowded level isn't cluttered.
    private void OnDrawGizmosSelected()
    {
        if (!Application.isPlaying) return;

        DrawFights();
        DrawRoomSearches();
    }

    // Each live room search: its rooms outlined, and for a spot outside every room its circle, faint (the flood stops at
    // doorways inside it), what is left unseen as dots, and how many search it.
    private void DrawRoomSearches()
    {
        foreach (RoomSearch search in _roomSearches.Live)
        {
            Gizmos.color = SearchColor;
            SearchArea area = search.Area;
            DrawSearchRooms(area);
            if (area.SpotRoom == null) DrawSearchCircle(area, Gizmos.color);
            foreach (Vector3 point in search.Coverage.Unseen) Gizmos.DrawSphere(point + Vector3.up * 0.1f, 0.08f);
#if UNITY_EDITOR
            UnityEditor.Handles.Label(area.Place + Vector3.up * 1.4f, $"Room search · {search.UserCount} searching · {search.Coverage.Unseen.Count} unseen");
#endif
        }
    }

    // The search's circle, faint, for one outside rooms; the colour is put back after.
    private static void DrawSearchCircle(SearchArea area, Color color)
    {
        Gizmos.color = new Color(color.r, color.g, color.b, 0.25f);
        DrawCircle(area.Place, area.Radius);
        Gizmos.color = color;
    }

    // Raised a little and drawn inside the room's own outline, so it reads as the search's mark and not the room's gizmo.
    private static void DrawSearchRooms(SearchArea area)
    {
        const float inset = 0.15f;
        foreach (Room room in area.Rooms)
        {
            if (room == null) continue;
            for (int i = 0; i < room.RectCount; i++)
            {
                GridArea rect = room.AreaOf(i);
                Vector3 c = rect.Centre + Vector3.up * 0.15f;
                float hx = Mathf.Max(0f, rect.HalfSize.x - inset), hz = Mathf.Max(0f, rect.HalfSize.y - inset);
                Vector3 a = c + new Vector3(-hx, 0f, -hz), b = c + new Vector3(-hx, 0f, hz);
                Vector3 d = c + new Vector3(hx, 0f, hz), e = c + new Vector3(hx, 0f, -hz);
                Gizmos.DrawLine(a, b);
                Gizmos.DrawLine(b, d);
                Gizmos.DrawLine(d, e);
                Gizmos.DrawLine(e, a);
            }
        }
    }

    // Each fight: a red ring round every member and a line joining them, so who fights together shows.
    private void DrawFights()
    {
        foreach (Fight fight in _fights.Fights)
        {
            Gizmos.color = Color.red;
            IReadOnlyList<EnemyController> members = fight.Members;
            for (int i = 0; i < members.Count; i++)
            {
                EnemyController a = members[i];
                if (a == null) continue;
                DrawCircle(a.transform.position, 0.8f);
                for (int j = i + 1; j < members.Count; j++)
                {
                    EnemyController b = members[j];
                    if (b != null) Gizmos.DrawLine(a.transform.position + Vector3.up * 0.3f, b.transform.position + Vector3.up * 0.3f);
                }
            }
#if UNITY_EDITOR
            if (members.Count > 0 && members[0] != null)
                UnityEditor.Handles.Label(members[0].transform.position + Vector3.up * 2.2f, $"{fight}: {members.Count} in it");
#endif
            DrawHuntPlan(fight);
            DrawPocket(fight, _holdTime);
        }
    }

    // The place the fight holds where Ruby went down: each cell hidden now a small square (they follow the watch as
    // enemies move; grey once it's found empty), each exit
    // green while a watching member sees it and grey while nobody does, ringed where the hidden ground runs on past
    // Pocket Reach, a cross at its centre, where holders aim, and a line to each holder's place. So you can see which ways out
    // she could slip by. The label counts how long nobody has had a sign of her against Hold Time, so a check about to start
    // shows, and names the lead while one checks.
    private static void DrawPocket(Fight fight, float holdTime)
    {
        HidingPocket pocket = fight.Pocket;
        if (pocket == null) return;
        var square = new Vector3(0.12f, 0.02f, 0.12f);
        Gizmos.color = fight.PocketFoundEmpty ? new Color(0.6f, 0.6f, 0.6f, 0.5f) : new Color(1f, 0.3f, 0.8f, 0.55f);
        foreach (Vector3 cell in pocket.Cells) Gizmos.DrawCube(cell + Vector3.up * 0.05f, square);

        // Who watches a way out past reach costs rays, and only this overlay asks, so it is worked out here.
        pocket.WatchExits();
        int watched = 0;
        foreach (PocketExit exit in pocket.Exits)
        {
            if (exit.Watched) watched++;
            Gizmos.color = exit.Watched ? Color.green : Color.grey;
            Gizmos.DrawCube(exit.Cell + Vector3.up * 0.07f, square * 1.4f);
            if (exit.PastReach) DrawCircle(exit.Cell, 0.18f);
        }

        Gizmos.color = new Color(1f, 0.3f, 0.8f);
        Vector3 c = pocket.Centre;
        Gizmos.DrawLine(c - Vector3.right * 0.3f, c + Vector3.right * 0.3f);
        Gizmos.DrawLine(c - Vector3.forward * 0.3f, c + Vector3.forward * 0.3f);

        // Each holder's place: a line from the pocket's centre to where they stopped closing in, so the string of them down a
        // corridor shows. The lead's walk is drawn on them (EnemyGizmos).
        Gizmos.color = new Color(1f, 0.3f, 0.8f, 0.5f);
        foreach (EnemyController member in fight.Members)
            if (member != null && member.Hold.TryGetStopSpot(out Vector3 stop)) Gizmos.DrawLine(c, stop + Vector3.up * 0.05f);
#if UNITY_EDITOR
        float unseen = fight.Unseen(pocket);
        // The lead can be destroyed mid-check until the board's next advance hands the check on.
        EnemyController lead = fight.Checker;
        string check = ReferenceEquals(lead, null) ? "" : $", {(lead != null ? lead.name : "a lead since destroyed")} checks ({Time.time - fight.CheckSince:0.0} s)";
        UnityEditor.Handles.Label(c + Vector3.up * 0.8f, $"{fight} holds: {pocket.Cells.Count} cells, {watched}/{pocket.Exits.Count} exits watched, no sign {unseen:0.0}/{holdTime:0.#} s{check}{(fight.PocketFoundEmpty ? ", found empty" : "")}");
#endif
    }

    // The fight's hunt plan: a cross where she vanished, each way out ranked, and a line from each hunter to the
    // spot they cover, so you can see the area being covered rather than one guess being swarmed.
    private static void DrawHuntPlan(Fight fight)
    {
        HuntPlan plan = fight.Plan;
        if (plan == null) return;
        Gizmos.color = Color.cyan;
        Vector3 v = plan.From + Vector3.up * 0.1f;
        Gizmos.DrawLine(v - Vector3.right * 0.5f, v + Vector3.right * 0.5f);
        Gizmos.DrawLine(v - Vector3.forward * 0.5f, v + Vector3.forward * 0.5f);
        foreach (HuntRoute route in plan.Routes)
        {
            Gizmos.DrawSphere(route.Spot + Vector3.up * 0.1f, 0.2f);
            Gizmos.DrawLine(v, route.Spot + Vector3.up * 0.1f);
#if UNITY_EDITOR
            UnityEditor.Handles.Label(route.Spot + Vector3.up * 0.6f, $"route {route.Rank}");
#endif
        }
        foreach (KeyValuePair<EnemyController, HuntSlot> pair in fight.Slots)
        {
            if (pair.Key == null) continue;
            Gizmos.DrawLine(pair.Key.transform.position + Vector3.up * 0.3f, pair.Value.Spot + Vector3.up * 0.1f);
            Gizmos.DrawWireSphere(pair.Value.Spot, 0.3f);
        }
    }

    private static readonly Color SearchColor = new(1f, 0.45f, 0.1f);

    // Ruby's last reported spot and how stale it is: the picture the squad is working from.
    private void OnDrawGizmos()
    {
        if (!Application.isPlaying) return;

        if (_showSoundRange) DrawSounds();

        if (Published.RedReported)
        {
            Gizmos.color = Color.yellow;
            Gizmos.DrawWireSphere(Published.Red.Position, 0.5f);
#if UNITY_EDITOR
            UnityEditor.Handles.Label(Published.Red.Position + Vector3.up * 0.8f, $"Ruby reported {Time.time - Published.Red.Time:0.0}s ago");
#endif
        }
    }
}
