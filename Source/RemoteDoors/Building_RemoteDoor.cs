using RimWorld;
using Verse;

namespace RemoteDoors
{
    /// <summary>
    /// A door that is held open for as long as it has power, and closes itself when power is cut.
    ///
    /// Rather than driving the door directly, this rides Building_Door's own close timer:
    /// DoorOpen(ticksToClose) writes ticksUntilClose, which Building_Door.Tick counts down
    /// before calling DoorTryClose. Renewing that budget faster than it drains keeps the door
    /// open; simply not renewing it lets vanilla close the door under vanilla's rules,
    /// including waiting for a pawn to clear the doorway first.
    ///
    /// With no power nothing here runs, so an unpowered remote door behaves as an ordinary
    /// door that colonists open by hand, including vanilla's hold-open toggle.
    /// </summary>
    public class Building_RemoteDoor : Building_Door
    {
        /// <summary>Ticks between renewals of the hold while powered.</summary>
        private const int RefreshInterval = 15;

        private bool wasPowered;

        /// <summary>
        /// Whether the door counts as a free way through: escaping prisoners look for one, an animal
        /// pen with one isn't enclosed, and routes add no time to open it. Vanilla says no for a door
        /// that would close within about 110 ticks, which is always so here, as the hold is renewed
        /// for less than that. While there is power the door doesn't close, like one on hold-open.
        /// Building_Door.Tick clears the reachability cache when this changes, also when power goes.
        /// </summary>
        public override bool FreePassage => (Open && DoorPowerOn) || base.FreePassage;

        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            base.SpawnSetup(map, respawningAfterLoad);

            if (powerComp == null)
            {
                Log.Error($"[RemoteDoors] {def.defName} uses Building_RemoteDoor but has no CompPowerTrader, so it can never be commanded open.");
            }

            // A loaded door keeps the wasPowered it was saved with. Resampling it here would lose
            // a power drop that happened between the last refresh and the save, so the door
            // would coast shut later than without the save. In Multiplayer everyone loads the
            // save when a player joins, also the host. On a standalone server players who stay
            // in the game don't, and the door closing later for some would be a desync.
            if (!respawningAfterLoad)
            {
                wasPowered = DoorPowerOn;
            }
        }

        public override void ExposeData()
        {
            base.ExposeData();

            // Saves from before this field was scribed load it as false, the unpowered default.
            // A door loaded while powered just renews its hold at the next refresh as usual.
            Scribe_Values.Look(ref wasPowered, "wasPowered", defaultValue: false);
        }

        protected override void Tick()
        {
            base.Tick();

            if (powerComp == null || !this.IsHashIntervalTick(RefreshInterval))
            {
                return;
            }

            bool powered = DoorPowerOn;

            if (powered)
            {
                // While there is power the switch is authoritative. Vanilla's hold-open latch
                // is a veto on closing that outranks everything else, so a leftover one would
                // silently keep the door open the next time power is cut - clearing it here
                // means hold-open only ever applies to an unpowered door.
                holdOpenInt = false;

                // Renew the close budget with more time than elapses before the next renewal,
                // so the countdown never reaches zero.
                DoorOpen(RefreshInterval * 3);
            }
            else if (wasPowered)
            {
                // Power just dropped. Collapse whatever budget is left so the door shuts on the
                // next tick instead of coasting for up to RefreshInterval * 3.
                DoorOpen(1);
            }

            wasPowered = powered;
        }

        public override string GetInspectString()
        {
            string baseString = base.GetInspectString();
            if (powerComp == null)
            {
                return baseString;
            }

            string status = DoorPowerOn
                ? "RemoteDoors_HeldOpenPowered".Translate()
                : "RemoteDoors_UnpoweredManual".Translate();

            return baseString.NullOrEmpty() ? status : baseString + "\n" + status;
        }
    }
}
