using SgaPods.Core.Models;

namespace SgaPods.Core.Protocol;

public sealed record StateUpdateResult(
    AccessorySnapshot Snapshot,
    bool StateChanged,
    bool? LidOpenedTransition,
    EarWearState? DebouncedAggregateEarTransition);

public sealed class AccessoryStateTracker
{
    public static readonly TimeSpan StaleTimeout = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan LidPopupCooldown = TimeSpan.FromSeconds(8);
    private const short UnavailableRssi = -127;
    private const int RssiWindowSize = 5;

    private readonly object _lock = new();
    private readonly Queue<short> _leftRssiWindow = new();
    private readonly Queue<short> _rightRssiWindow = new();
    private ParsedProximityPacket? _leftSource;
    private ParsedProximityPacket? _rightSource;
    private AccessorySnapshot? _currentSnapshot;
    private AccessoryModel _boundModel = AccessoryModel.Unknown;
    private string _displayNameOverride = string.Empty;
    private bool _bluetoothConnected;
    private short _rssiFloor = -80;
    private int _earDebounceMs = 300;
    private EarPauseMode _earPauseMode = EarPauseMode.BothEarsRemoved;
    private bool? _lastLidOpen;
    private DateTimeOffset? _lastLidPopupAtUtc;

    private EarWearState _rawAggregateEar = EarWearState.Unknown;
    private EarWearState? _pendingAggregateEar;
    private DateTimeOffset? _pendingEarSinceUtc;
    private EarWearState? _publishedAggregateEar;

    public void Configure(
        short rssiFloor,
        int earDebounceMs,
        AccessoryModel boundModel = AccessoryModel.Unknown,
        string? displayNameOverride = null,
        EarPauseMode earPauseMode = EarPauseMode.BothEarsRemoved)
    {
        lock (_lock)
        {
            _rssiFloor = Math.Clamp(rssiFloor, (short)-100, (short)-40);
            _earDebounceMs = Math.Clamp(earDebounceMs, 100, 1500);
            _boundModel = boundModel;
            _displayNameOverride = displayNameOverride?.Trim() ?? string.Empty;
            _earPauseMode = earPauseMode;
        }
    }

    public void SetBluetoothConnected(bool connected)
    {
        lock (_lock)
        {
            _bluetoothConnected = connected;
            if (_currentSnapshot is not null)
            {
                _currentSnapshot = _currentSnapshot with { IsBluetoothConnected = connected };
            }
        }
    }

    public AccessorySnapshot? CurrentSnapshot
    {
        get
        {
            lock (_lock)
            {
                return _currentSnapshot;
            }
        }
    }

    public void Reset()
    {
        lock (_lock)
        {
            _leftSource = null;
            _rightSource = null;
            _leftRssiWindow.Clear();
            _rightRssiWindow.Clear();
            _currentSnapshot = null;
            _lastLidOpen = null;
            _rawAggregateEar = EarWearState.Unknown;
            _pendingAggregateEar = null;
            _pendingEarSinceUtc = null;
            _publishedAggregateEar = null;
        }
    }

    public StateUpdateResult? ProcessPacket(ParsedProximityPacket packet)
    {
        lock (_lock)
        {
            if (!IsPacketAcceptedLocked(packet))
            {
                return null;
            }

            bool fromLeft = packet.BroadcastingSide == EarSide.Left;
            ref ParsedProximityPacket? sameSide = ref (fromLeft ? ref _leftSource : ref _rightSource);
            ref ParsedProximityPacket? peerSide = ref (fromLeft ? ref _rightSource : ref _leftSource);
            Queue<short> sameWindow = fromLeft ? _leftRssiWindow : _rightRssiWindow;
            Queue<short> peerWindow = fromLeft ? _rightRssiWindow : _leftRssiWindow;

            if (sameSide is not null && sameSide.BleAddress != packet.BleAddress && HasBatteryConflict(packet, sameSide))
            {
                sameWindow.Clear();
            }

            if (peerSide is not null &&
                HasBatteryConflict(packet, peerSide) &&
                IsStrongerCompleteReport(packet, peerSide, GetAverageRssiLocked(peerWindow, peerSide.Rssi)))
            {
                peerSide = null;
                peerWindow.Clear();
            }

            sameSide = packet;
            RecordRssiLocked(sameWindow, packet.Rssi);

            AccessorySnapshot merged = BuildMergedSnapshotLocked(packet.TimestampUtc);
            bool stateChanged = !SnapshotsEqual(_currentSnapshot, merged);
            _currentSnapshot = merged;

            bool? lidTransition = EvaluateLidTransitionLocked(merged, packet.TimestampUtc);
            EarWearState? earTransition = UpdateEarDebounceLocked(merged, packet.TimestampUtc);

            return new StateUpdateResult(merged, stateChanged, lidTransition, earTransition);
        }
    }

    public EarWearState? EvaluatePendingDebounce(DateTimeOffset nowUtc)
    {
        lock (_lock)
        {
            if (_pendingAggregateEar is null || _pendingEarSinceUtc is null)
            {
                return null;
            }

            if ((nowUtc - _pendingEarSinceUtc.Value).TotalMilliseconds < _earDebounceMs)
            {
                return null;
            }

            EarWearState target = _pendingAggregateEar.Value;
            _pendingAggregateEar = null;
            _pendingEarSinceUtc = null;

            if (_publishedAggregateEar is null)
            {
                if (target != EarWearState.Unknown)
                {
                    _publishedAggregateEar = target;
                }
                return null;
            }

            if (target != EarWearState.Unknown && target != _publishedAggregateEar)
            {
                _publishedAggregateEar = target;
                return target;
            }

            return null;
        }
    }

    public bool CheckExpiry(DateTimeOffset nowUtc)
    {
        lock (_lock)
        {
            if (_currentSnapshot is null)
            {
                return false;
            }

            bool expired = false;
            if (_leftSource is not null && nowUtc - _leftSource.TimestampUtc > StaleTimeout)
            {
                _leftSource = null;
                expired = true;
            }
            if (_rightSource is not null && nowUtc - _rightSource.TimestampUtc > StaleTimeout)
            {
                _rightSource = null;
                expired = true;
            }

            if (_leftSource is null && _rightSource is null)
            {
                Reset();
                return true;
            }

            if (expired)
            {
                _currentSnapshot = BuildMergedSnapshotLocked(nowUtc);
            }

            return false;
        }
    }

    private bool IsPacketAcceptedLocked(ParsedProximityPacket packet)
    {
        if (packet.Model == AccessoryModel.Unknown)
        {
            return false;
        }

        if (_boundModel != AccessoryModel.Unknown && packet.Model != _boundModel)
        {
            return false;
        }

        bool knownAddress =
            (_leftSource is not null && _leftSource.BleAddress == packet.BleAddress) ||
            (_rightSource is not null && _rightSource.BleAddress == packet.BleAddress);

        if (packet.Rssi < _rssiFloor && !knownAddress)
        {
            return false;
        }

        bool fromLeft = packet.BroadcastingSide == EarSide.Left;
        ParsedProximityPacket? sameSide = fromLeft ? _leftSource : _rightSource;
        ParsedProximityPacket? peerSide = fromLeft ? _rightSource : _leftSource;
        Queue<short> sameWindow = fromLeft ? _leftRssiWindow : _rightRssiWindow;
        Queue<short> peerWindow = fromLeft ? _rightRssiWindow : _leftRssiWindow;

        if (sameSide is not null && sameSide.Model != packet.Model)
        {
            return false;
        }
        if (peerSide is not null && peerSide.Model != packet.Model)
        {
            return false;
        }

        if (sameSide is not null && sameSide.BleAddress != packet.BleAddress)
        {
            if ((sameSide.LeftBattery.IsAvailable && !packet.LeftBattery.IsAvailable) ||
                (sameSide.RightBattery.IsAvailable && !packet.RightBattery.IsAvailable))
            {
                return false;
            }

            if (HasBatteryConflict(packet, sameSide) &&
                !IsStrongerCompleteReport(packet, sameSide, GetAverageRssiLocked(sameWindow, sameSide.Rssi)))
            {
                return false;
            }
        }

        if (peerSide is not null && HasBatteryConflict(packet, peerSide) &&
            !IsStrongerCompleteReport(packet, peerSide, GetAverageRssiLocked(peerWindow, peerSide.Rssi)))
        {
            return false;
        }

        return true;
    }

    private AccessorySnapshot BuildMergedSnapshotLocked(DateTimeOffset nowUtc)
    {
        ParsedProximityPacket primary = PickMoreRecent(_leftSource, _rightSource)!;

        ParsedProximityPacket? leftPick = PickForCondition(_leftSource, _rightSource, p => p.LeftBattery.IsAvailable);
        ParsedProximityPacket? rightPick = PickForCondition(_leftSource, _rightSource, p => p.RightBattery.IsAvailable);
        ParsedProximityPacket? casePick = PickForCondition(_leftSource, _rightSource, p => p.CaseBattery.IsAvailable);

        AccessoryModel model = primary.Model;
        string displayName = string.IsNullOrWhiteSpace(_displayNameOverride)
            ? model.GetDisplayName()
            : _displayNameOverride;

        return new AccessorySnapshot(
            Model: model,
            DisplayName: displayName,
            Left: leftPick?.LeftBattery ?? primary.LeftBattery,
            Right: rightPick?.RightBattery ?? primary.RightBattery,
            Case: casePick?.CaseBattery ?? primary.CaseBattery,
            LeftEar: leftPick?.LeftEar ?? primary.LeftEar,
            RightEar: rightPick?.RightEar ?? primary.RightEar,
            BothInCase: primary.BothInCase,
            IsLidOpen: primary.IsLidOpen,
            Rssi: primary.Rssi,
            PrimarySide: primary.BroadcastingSide,
            ColorCode: primary.ColorCode,
            LastSeenUtc: primary.TimestampUtc > nowUtc ? primary.TimestampUtc : nowUtc,
            IsBluetoothConnected: _bluetoothConnected);
    }

    private bool? EvaluateLidTransitionLocked(AccessorySnapshot snapshot, DateTimeOffset nowUtc)
    {
        if (!snapshot.Model.HasChargingCase() || !snapshot.BothInCase)
        {
            return null;
        }

        bool? previous = _lastLidOpen;
        _lastLidOpen = snapshot.IsLidOpen;

        if (snapshot.IsLidOpen && previous != true)
        {
            if (_lastLidPopupAtUtc is not null && nowUtc - _lastLidPopupAtUtc.Value <= LidPopupCooldown)
            {
                return null;
            }
            _lastLidPopupAtUtc = nowUtc;
            return true;
        }

        if (!snapshot.IsLidOpen && previous == true)
        {
            return false;
        }

        return null;
    }

    private EarWearState? UpdateEarDebounceLocked(AccessorySnapshot snapshot, DateTimeOffset nowUtc)
    {
        EarWearState aggregate = ComputeAggregateEarState(snapshot, _earPauseMode);
        if (aggregate == EarWearState.Unknown)
        {
            return null;
        }

        if (_publishedAggregateEar is null)
        {
            _publishedAggregateEar = aggregate;
            _rawAggregateEar = aggregate;
            _pendingAggregateEar = null;
            _pendingEarSinceUtc = null;
            return null;
        }

        if (aggregate == _publishedAggregateEar)
        {
            _rawAggregateEar = aggregate;
            _pendingAggregateEar = null;
            _pendingEarSinceUtc = null;
            return null;
        }

        if (_pendingAggregateEar != aggregate)
        {
            _rawAggregateEar = aggregate;
            _pendingAggregateEar = aggregate;
            _pendingEarSinceUtc = nowUtc;
            return null;
        }

        if (_pendingEarSinceUtc is not null &&
            (nowUtc - _pendingEarSinceUtc.Value).TotalMilliseconds >= _earDebounceMs)
        {
            _pendingAggregateEar = null;
            _pendingEarSinceUtc = null;
            _publishedAggregateEar = aggregate;
            return aggregate;
        }

        return null;
    }

    private static EarWearState ComputeAggregateEarState(AccessorySnapshot snapshot, EarPauseMode mode)
    {
        if (!snapshot.Model.HasChargingCase())
        {
            return snapshot.LeftEar != EarWearState.Unknown ? snapshot.LeftEar : snapshot.RightEar;
        }

        if (mode == EarPauseMode.AnyEarRemoved)
        {
            if (snapshot.LeftEar == EarWearState.InEar && snapshot.RightEar == EarWearState.InEar)
            {
                return EarWearState.InEar;
            }

            if ((snapshot.LeftEar == EarWearState.InEar && snapshot.RightEar == EarWearState.InCase) ||
                (snapshot.RightEar == EarWearState.InEar && snapshot.LeftEar == EarWearState.InCase))
            {
                return EarWearState.InEar;
            }

            if (snapshot.LeftEar == EarWearState.InCase && snapshot.RightEar == EarWearState.InCase)
            {
                return EarWearState.InCase;
            }

            if (snapshot.LeftEar == EarWearState.OutOfEar || snapshot.RightEar == EarWearState.OutOfEar)
            {
                return EarWearState.OutOfEar;
            }

            return EarWearState.Unknown;
        }

        if (snapshot.LeftEar == EarWearState.InEar || snapshot.RightEar == EarWearState.InEar)
        {
            return EarWearState.InEar;
        }

        if (snapshot.LeftEar == EarWearState.Unknown || snapshot.RightEar == EarWearState.Unknown)
        {
            return EarWearState.Unknown;
        }

        if (snapshot.LeftEar == EarWearState.InCase && snapshot.RightEar == EarWearState.InCase)
        {
            return EarWearState.InCase;
        }

        return EarWearState.OutOfEar;
    }

    private static bool HasBatteryConflict(ParsedProximityPacket a, ParsedProximityPacket b)
    {
        static bool Differs(BatteryReading x, BatteryReading y) =>
            x.IsAvailable && y.IsAvailable && Math.Abs(x.Percentage!.Value - y.Percentage!.Value) > 10;

        return Differs(a.LeftBattery, b.LeftBattery) ||
               Differs(a.RightBattery, b.RightBattery) ||
               Differs(a.CaseBattery, b.CaseBattery);
    }

    private static void RecordRssiLocked(Queue<short> window, short rssi)
    {
        if (rssi == UnavailableRssi)
        {
            return;
        }

        if (window.Count >= RssiWindowSize)
        {
            window.Dequeue();
        }
        window.Enqueue(rssi);
    }

    private static short GetAverageRssiLocked(Queue<short> window, short fallback)
    {
        if (window.Count == 0)
        {
            return fallback;
        }

        int sum = 0;
        foreach (short sample in window)
        {
            sum += sample;
        }
        return (short)(sum / window.Count);
    }

    private static bool IsStrongerCompleteReport(
        ParsedProximityPacket candidate,
        ParsedProximityPacket cached,
        short cachedAverageRssi)
    {
        if (candidate.Rssi == UnavailableRssi ||
            !candidate.LeftBattery.IsAvailable ||
            !candidate.RightBattery.IsAvailable)
        {
            return false;
        }

        if (cached.Rssi == UnavailableRssi || cachedAverageRssi == UnavailableRssi)
        {
            return true;
        }

        return candidate.Rssi >= cachedAverageRssi + 12;
    }

    private static ParsedProximityPacket? PickMoreRecent(ParsedProximityPacket? a, ParsedProximityPacket? b)
    {
        if (a is null) return b;
        if (b is null) return a;
        return a.TimestampUtc >= b.TimestampUtc ? a : b;
    }

    private static ParsedProximityPacket? PickForCondition(
        ParsedProximityPacket? a,
        ParsedProximityPacket? b,
        Func<ParsedProximityPacket, bool> predicate)
    {
        bool aOk = a is not null && predicate(a);
        bool bOk = b is not null && predicate(b);
        if (aOk && bOk)
        {
            return a!.TimestampUtc >= b!.TimestampUtc ? a : b;
        }
        return aOk ? a : bOk ? b : null;
    }

    private static bool SnapshotsEqual(AccessorySnapshot? a, AccessorySnapshot b)
    {
        if (a is null) return false;
        return a.Model == b.Model &&
               a.DisplayName == b.DisplayName &&
               a.Left == b.Left &&
               a.Right == b.Right &&
               a.Case == b.Case &&
               a.LeftEar == b.LeftEar &&
               a.RightEar == b.RightEar &&
               a.BothInCase == b.BothInCase &&
               a.IsLidOpen == b.IsLidOpen &&
               a.IsBluetoothConnected == b.IsBluetoothConnected;
    }
}
