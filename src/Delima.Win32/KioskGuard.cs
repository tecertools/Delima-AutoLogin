namespace Delima.Win32;

/// <summary>
/// Dual-layer injection protection shield (BlockInput + TopmostOverlay) specified in §4.2.
/// </summary>
public static class KioskGuard
{
    /// <summary>
    /// Scope returned when engaging injection protection. Disposing this scope
    /// removes the overlay and unblocks input.
    /// </summary>
    public sealed class InjectionShieldScope : IDisposable
    {
        private readonly TopmostOverlay? _overlay;
        private bool _disposed;

        public bool BlockInputGranted { get; }

        internal InjectionShieldScope(TopmostOverlay? overlay, bool blockInputGranted)
        {
            _overlay = overlay;
            BlockInputGranted = blockInputGranted;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            try
            {
                NativeMethods.BlockInput(false);
            }
            catch
            {
                // Best effort unblock
            }

            _overlay?.Dispose();
        }
    }

    /// <summary>
    /// Engages the injection shield (TopmostOverlay + BlockInput) for the duration of the returned scope.
    /// §4.2: BlockInput is attempted and tracked (denied on standard non-elevated accounts),
    /// while the TopmostOverlay provides the guaranteed focus-protection defense.
    /// </summary>
    public static InjectionShieldScope EngageInjectionShield()
    {
        var blockInputGranted = false;
        try
        {
            blockInputGranted = NativeMethods.BlockInput(true);
        }
        catch
        {
            blockInputGranted = false;
        }

        TopmostOverlay? overlay = null;
        try
        {
            overlay = new TopmostOverlay();
        }
        catch
        {
            // If overlay window fails to initialize, continue with BlockInput result
        }

        return new InjectionShieldScope(overlay, blockInputGranted);
    }
}
