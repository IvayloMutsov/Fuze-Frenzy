using Unity.Netcode.Components;

namespace FuseFrenzy
{
    /// <summary>
    /// NetworkTransform where the OWNER moves the object (client-authoritative position).
    /// Responsive, but not cheat-proof: a modified client could report any position.
    /// (In Netcode 2.x you can get the same result by setting "Authority Mode = Owner" on a plain
    /// NetworkTransform; this class keeps the classic pattern from the Netcode docs.)
    /// </summary>
    public class ClientNetworkTransform : NetworkTransform
    {
        protected override bool OnIsServerAuthoritative() => false;
    }
}
