param([Parameter(Mandatory)][string]$PublishPath, [switch]$LoadNative)
$ErrorActionPreference = 'Stop'
$publishRoot = (Resolve-Path -LiteralPath $PublishPath).Path
$required = @(
    'MelodayMusic.exe', 'MelodayMusic.dll', 'MelodayMusic.Core.dll', 'MelodayMusic.pri',
    'coreclr.dll', 'hostfxr.dll', 'Microsoft.UI.Xaml.dll',
    'Microsoft.ML.OnnxRuntime.dll', 'onnxruntime.dll', 'onnxruntime_providers_shared.dll',
    'Meloday.ProjectM.dll', 'projectM-4.dll', 'glew32.dll',
    'msvcp140.dll', 'msvcp140_1.dll', 'vcruntime140.dll', 'vcruntime140_1.dll',
    'Assets/Engine/audio.onnx', 'Assets/Engine/text-w8.onnx', 'Assets/Engine/tokenizer.json',
    'Assets/Engine/descriptors.json', 'Assets/Fonts/DMSans.ttf'
)
foreach ($name in $required) {
    $file = Join-Path $publishRoot $name
    if (-not (Test-Path -LiteralPath $file -PathType Leaf) -or (Get-Item -LiteralPath $file).Length -eq 0) {
        throw "Required release file missing or empty: $name"
    }
}
$runtimeVersion = [Reflection.AssemblyName]::GetAssemblyName((Join-Path $publishRoot 'Microsoft.ML.OnnxRuntime.dll')).Version
if ($runtimeVersion -ne [version]'1.23.2.0') { throw "Unexpected ONNX managed runtime: $runtimeVersion" }
$fonts = @(Get-ChildItem -LiteralPath (Join-Path $publishRoot 'Assets/Fonts') -Filter '*.ttf')
if ($fonts.Count -ne 1 -or $fonts[0].Name -ne 'DMSans.ttf') { throw 'The release must contain only the bundled DM Sans font.' }
if ($LoadNative) {
    $handles = [Collections.Generic.List[IntPtr]]::new()
    try {
        foreach ($name in 'vcruntime140.dll','vcruntime140_1.dll','msvcp140.dll','msvcp140_1.dll','glew32.dll','projectM-4.dll','Meloday.ProjectM.dll','onnxruntime.dll','onnxruntime_providers_shared.dll') {
            $handles.Add([Runtime.InteropServices.NativeLibrary]::Load((Join-Path $publishRoot $name)))
        }
    }
    finally {
        for ($i = $handles.Count - 1; $i -ge 0; $i--) { [Runtime.InteropServices.NativeLibrary]::Free($handles[$i]) }
    }
}
Write-Host "Verified $($required.Count) required release files, the pinned ONNX assembly and bundled font."
