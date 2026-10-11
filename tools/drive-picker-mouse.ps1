# Drives the real mouse cursor so the host's WH_MOUSE_LL hook can see motion.
#
# Why a separate script: the sandboxed Node runtime cannot spawn processes, and the
# cursor must be moved by the OS so the low-level hook chain fires. Coordinates are
# physical pixels.
#
# 🔴 Measured fact: `SetCursorPos` does NOT reach a WH_MOUSE_LL hook (it goes straight
#    to win32k), while `mouse_event`/`SendInput` DO. The first sampling run therefore
#    recorded hooks=0 frames=0 even though the cursor really moved — the wheel events
#    (which do go through the input queue) fired normally. Hence: move with mouse_event.
#
# Usage:
#   & "...\drive-picker-mouse.ps1" -StartDelayMs 6000 -Steps 300                  # HUD only
#   & "...\drive-picker-mouse.ps1" -StartDelayMs 6000 -Steps 300 -EnterMagnifier  # + magnifier

param(
    [int]$StartDelayMs = 6000,
    [int]$Steps = 300,
    [int]$StepDelayMs = 8,
    [switch]$EnterMagnifier
)

Add-Type -AssemblyName System.Windows.Forms

Add-Type -Namespace Native -Name Input -MemberDefinition @'
[DllImport("user32.dll")] public static extern void mouse_event(uint flags, int dx, int dy, int data, int extra);
'@

$MOUSEEVENTF_MOVE = 0x0001
$MOUSEEVENTF_ABSOLUTE = 0x8000
$MOUSEEVENTF_WHEEL = 0x0800

$bounds = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
$cx = $bounds.Width / 2.0
$cy = $bounds.Height / 2.0
$radius = [Math]::Min($cx, $cy) * 0.55

# Absolute mouse_event wants 0..65535 across the primary screen.
function Move-To([int]$x, [int]$y) {
    $nx = [int][Math]::Round($x * 65535.0 / ($bounds.Width - 1))
    $ny = [int][Math]::Round($y * 65535.0 / ($bounds.Height - 1))
    [Native.Input]::mouse_event($MOUSEEVENTF_MOVE -bor $MOUSEEVENTF_ABSOLUTE, $nx, $ny, 0, 0)
}

Write-Output "waiting ${StartDelayMs}ms before starting motion"
Start-Sleep -Milliseconds $StartDelayMs

Write-Output ("primary screen {0}x{1}, spiral r={2:N0}, {3} steps, magnifier={4}" -f `
    $bounds.Width, $bounds.Height, $radius, $Steps, [bool]$EnterMagnifier)

for ($i = 0; $i -lt $Steps; $i++) {
    # A slowly expanding spiral: every step is one real cursor move, which the host
    # sees as one WM_MOUSEMOVE through its installed low-level hook.
    $angle = $i * 0.13
    $r = $radius * (0.35 + 0.65 * ($i / [double]$Steps))
    Move-To ([int]($cx + [Math]::Cos($angle) * $r)) ([int]($cy + [Math]::Sin($angle) * $r))

    # Wheel up (once available): enters the magnifier and steps its zoom level, which
    # is the heaviest per-frame path (region capture + window move).
    if ($EnterMagnifier -and ($i -eq 60 -or $i -eq 61 -or $i -eq 62)) {
        [Native.Input]::mouse_event($MOUSEEVENTF_WHEEL, 0, 0, 120, 0)
    }

    Start-Sleep -Milliseconds $StepDelayMs
}

Start-Sleep -Milliseconds 400
Move-To ([int]$cx) ([int]$cy)
Write-Output "motion done"
