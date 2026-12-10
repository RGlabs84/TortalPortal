namespace TortalPortal
{
    // Who may use a portal (the rules are PortalAccess's). Its own file since 1.7.1 so the offline check can compile it
    // without the game: AccessCloak.cs reads and writes these.
    public enum PortalAccessProfile
    {
        Public = 0,
        OwnerOnly = 1,
        Guild = 2,
        AdminsOnly = 3
    }
}
