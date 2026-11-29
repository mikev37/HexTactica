namespace HexTactica.AI {

    /// <summary>
    /// Switches for the supply and transport fixes of 2026-11-29 (AI_SUPPLY_FOLLOW.md, "To fix"), one per fix, all on.
    /// Internal and static, so they never show in the editor; the headless runner turns them off one at a time
    /// (AIFIX_OFF=name,name) to measure each.
    /// </summary>
    internal static class AIFixes {
        /// <summary>1. Value planner: a supply unit aboard is linked where its transport could reach supplied ground in a move
        /// (SupplyNetwork.WithinMoveOfSupply), not only where it stands on supplied ground.</summary>
        internal static bool CarriedLinkTest = true;
        /// <summary>2. Value planner: a supply unit aboard is placed over its transport's drive tonight (it stays aboard), not its own walk.</summary>
        internal static bool CarriedCandidates = true;
        /// <summary>3. Value planner: our units out of supply (where they stand) count as the units heading somewhere do:
        /// supply brought nearer them is worth something even before it reaches them.</summary>
        internal static bool GapCoverage = true;
        /// <summary>4. Chain: a link aboard with nothing to add and no duty (no unit or supply unit would lose supply without
        /// it) is spare, as one on foot is; it no longer holds as a link where its transport stands.</summary>
        internal static bool IdleCarriedSpare = true;
        /// <summary>5. Chain: spacing applies to a front's only link too (crowding a supply building or another front's link).</summary>
        internal static bool SoleLinkSpacing = true;
        /// <summary>6. Logistics: a link one front's chain released for crowding is not taken again by the next front's chain,
        /// and spacing counts the links the fronts before it kept.</summary>
        internal static bool NoRetake = true;
        /// <summary>7. Chain: a link aboard takes, of the posts its transport reaches that keep its duty (the chain no shorter,
        /// nobody cut off), the one that brings the most of our units into supply: the side-step.</summary>
        internal static bool SideStep = true;
        /// <summary>8. Logistics: fronts by size, the campaign's and the ordinary ones together (campaign first only between equals).</summary>
        internal static bool FrontsBySize = true;
        /// <summary>9. Transports: each publishes the route it means to take before anyone boards (AITransportRoutes); a rider
        /// boards only a transport whose route takes it nearer its ground than its walk would.</summary>
        internal static bool Routes = true;
        /// <summary>10. Transports: with what is actually aboard, the transport chooses again — a supply plan with no supply
        /// unit aboard is dropped; a spare supply unit and riders compete on value.</summary>
        internal static bool Replan = true;
        /// <summary>11. Transports: one that holds keeps its riders aboard unless it would be destroyed where it stands.</summary>
        internal static bool HoldKeepsRiders = true;
        /// <summary>12. Riders: aboard a transport whose route does not serve them (it holds, or ends no nearer their ground
        /// than they could walk), they get off on their own and walk.</summary>
        internal static bool RidersLeave = true;

        /// <summary>13. Supply: a supply unit on foot with a transport it can get into this turn gets in (supply goes in transports),
        /// unless that would leave someone it keeps supplied out of supply; the transport then places it over its drive the same
        /// turn. A transport held for a supply unit on foot (AIAssault.SupplyTransports) is the supply's: no rider takes it.</summary>
        internal static bool SupplyBoards = true;

        /// <summary>Sets a switch by name (the headless runner). False: no such switch.</summary>
        internal static bool Set(string name, bool on) {
            System.Reflection.FieldInfo f = typeof(AIFixes).GetField(name.Trim(), System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
            if (f == null || f.FieldType != typeof(bool)) return false;
            f.SetValue(null, on);
            return true;
        }
    }
}
