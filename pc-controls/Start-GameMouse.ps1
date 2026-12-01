[CmdletBinding(DefaultParameterSetName='Play')]
param(
    [Parameter(Mandatory,ParameterSetName='Check')][switch]$SelfTest,
    [Parameter(Mandatory,ParameterSetName='Stop')][switch]$Stop,
    [Parameter(Mandatory,ParameterSetName='Edit')][ValidateRange(0.5,5.0)][double]$SetSensitivity,
    [Parameter(Mandatory,ParameterSetName='Stop')][Parameter(Mandatory,ParameterSetName='Play')][ValidateRange(1,2147483647)][int]$GameProcessId,
    [Parameter(Mandatory,ParameterSetName='Play')][string]$GameExecutable,
    [Parameter(ParameterSetName='Play')][string]$ClientLibrary,
    [Parameter(ParameterSetName='Play')][ValidatePattern('^[a-fA-F0-9]{64}$')][string]$ClientSha256 = '00303F99E1968D523FBD08A7C691D60D145B7335059EC593947841D124C10875',
    [Parameter(ParameterSetName='Play')][ValidateRange(0.5,5.0)][double]$Sensitivity = 2.4
)
$ErrorActionPreference = 'Stop'
$settingsFile = Join-Path $PSScriptRoot 'mouse-sensitivity.txt'
if ($PSCmdlet.ParameterSetName -eq 'Edit') {
    $text = $SetSensitivity.ToString([Globalization.CultureInfo]::InvariantCulture)
    $temp = $settingsFile + '.' + [guid]::NewGuid().ToString('N') + '.tmp'
    try {
        [IO.File]::WriteAllText($temp,$text,[Text.UTF8Encoding]::new($false))
        if ([IO.File]::Exists($settingsFile)) {
            [IO.File]::Replace($temp,$settingsFile,[System.Management.Automation.Language.NullString]::Value)
        } else { [IO.File]::Move($temp,$settingsFile) }
    }
    finally { if ([IO.File]::Exists($temp)) { [IO.File]::Delete($temp) } }
    Write-Output "Saved camera sensitivity $SetSensitivity. The helper reads it within one second."
    return
}
if ($Stop) {
    try {
        $stopEvent = [Threading.EventWaitHandle]::OpenExisting("Local\VIctoryMouseCameraStop-$GameProcessId")
    } catch [Threading.WaitHandleCannotBeOpenedException] {
        Write-Output 'No running helper for this PID exposes the stop control.'
        return
    }
    try { [void]$stopEvent.Set() } finally { $stopEvent.Dispose() }
    Write-Output 'Requested a clean mouse-helper shutdown.'
    return
}
if (![Environment]::Is64BitProcess -or $PSVersionTable.PSEdition -ne 'Desktop') {
    throw 'Use 64-bit Windows PowerShell to run this helper.'
}
$source = @('MouseCamera.cs','Bindings.cs','BindingInput.cs','BindingHooks.cs','VirtualGamepad.cs','GameMouseWindow.cs') | ForEach-Object { Join-Path $PSScriptRoot $_ }
Add-Type -Path $source -ReferencedAssemblies 'System.dll','System.Windows.Forms.dll'
[VictoryInput.MouseCamera]::SelfTest()
[VictoryInput.BindingInput]::SelfTest()
if ($SelfTest) {
    Write-Output 'Passed camera response, sensitivity, ABI, binding validation, press/release, aliases, trigger taps, movement, focus and configuration-change tests.'
    return
}
$image = (Resolve-Path -LiteralPath $GameExecutable).ProviderPath
if (!$ClientLibrary) { $ClientLibrary = Join-Path $PSScriptRoot 'vendor/ViGEmClient.dll' }
$library = (Resolve-Path -LiteralPath $ClientLibrary).ProviderPath
if ([IO.Path]::GetFileName($image) -ine 'nandomneto.exe') { throw 'Expected the private VIctory executable.' }

# Hold a read lock while verifying and loading the SDK image.
$stream = [IO.File]::Open($library, 'Open', 'Read', 'Read')
try {
    $hash = (Get-FileHash -InputStream $stream -Algorithm SHA256).Hash
    if ($hash -ine $ClientSha256) { throw 'ViGEm client checksum mismatch.' }
    if ($PSBoundParameters.ContainsKey('Sensitivity')) { $settingsFile = $null }
    [VictoryInput.GameMouse]::Run($GameProcessId,$image,$library,$Sensitivity,$settingsFile,(Join-Path $PSScriptRoot 'bindings.ini'))
}
finally { $stream.Dispose() }
