param([Parameter(Mandatory)][string]$Player, [Parameter(Mandatory)][string]$CecilPath, [switch]$Distribution)
$ErrorActionPreference = 'Stop'
$data = Join-Path $Player 'AffdataEdit_Data'
$managed = Join-Path $data 'Managed'
if (!(Test-Path -LiteralPath (Join-Path $Player '.tiered-test-copy'))) { throw 'Expected a disposable test extraction.' }
$refs = @('mscorlib','netstandard','UnityEngine.CoreModule','UnityEngine.UIModule','UnityEngine.UI','Unity.TextMeshPro','Arcade','LitMotion','UniTask','UnityEngine.UnityWebRequestModule','Affdata.Core','Newtonsoft.Json') |
    ForEach-Object { '/r:' + (Join-Path $managed ($_ + '.dll')) }
$sources = @((Join-Path $PSScriptRoot 'UpdateWindowProbe.cs'))
if ($Distribution) { $sources += Join-Path $PSScriptRoot 'DistributionProbe.cs' }
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /target:library /nostdlib $refs "/out:$managed\UpdateWindowProbe.dll" $sources
if ($LASTEXITCODE -ne 0) { throw 'Test probe did not compile.' }

# Replace the updater only in this extraction with a local launch witness.
if (!$Distribution) {
$witness = Join-Path $Player 'UpdaterWitness.cs'
[IO.File]::WriteAllText($witness, 'using System; using System.IO; class UpdaterWitness { static void Main() { File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "updater-started"), "started"); } }')
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe "/out:$Player\AffdataEdit-Updater.exe" $witness
if ($LASTEXITCODE -ne 0) { throw 'Updater witness did not compile.' }
}

# Redirect just the manifest GET in the disposable assembly when a fixture exists.
# All parsing, layout, button handling and startup code still runs in the real player.
Add-Type -Path $CecilPath
$dll = Join-Path $managed 'Arcade.dll'
$resolver = [Mono.Cecil.DefaultAssemblyResolver]::new()
$resolver.AddSearchDirectory($managed)
$reader = [Mono.Cecil.ReaderParameters]::new()
$reader.AssemblyResolver = $resolver
$asm = [Mono.Cecil.AssemblyDefinition]::ReadAssembly($dll, $reader)
try {
    $type = $asm.MainModule.GetType('Arcade.Compose.AdeUpdateChecker')
    $state = @($type.NestedTypes | Where-Object Name -like '<CheckAtStartup>*')
    $move = $state.Methods | Where-Object Name -eq 'MoveNext'
    $gets = @($move.Body.Instructions | Where-Object { $_.Operand -and $_.Operand.ToString() -match 'UnityWebRequest::Get\(System.String\)' })
    if ($gets.Count -ne 1) { throw 'Expected one manifest GET.' }
    $exists = $move.Body.Instructions | Where-Object { $_.Operand -and $_.Operand.ToString() -match 'System.IO.File::Exists\(System.String\)' } | Select-Object -First 1
    if (!$exists) { throw 'File.Exists reference missing' }
    $get = $gets[0]
    $il = $move.Body.GetILProcessor()
    $op = [Mono.Cecil.Cil.OpCodes]
    $fixture = Join-Path $Player 'fixture.json'
    $il.InsertBefore($get, $il.Create($op::Ldstr, $fixture))
    $il.InsertBefore($get, $il.Create($op::Call, $exists.Operand))
    $il.InsertBefore($get, $il.Create($op::Brfalse, $get))
    $il.InsertBefore($get, $il.Create($op::Pop))
    $il.InsertBefore($get, $il.Create($op::Ldstr, ([Uri]$fixture).AbsoluteUri))
    if ($Distribution) {
        $observer = [Mono.Cecil.AssemblyDefinition]::ReadAssembly((Join-Path $managed 'UpdateWindowProbe.dll'), $reader)
        try {
            # Observe the native folder picker boundary without opening a shell window.
            $picker = $asm.MainModule.GetType('Arcade.Util.Shell.FileBrowser').Methods | Where-Object Name -eq 'OpenFolderDialog'
            $observePicker = $observer.MainModule.GetType('DistributionProbe').Methods | Where-Object Name -eq 'ObserveFolderPicker'
            $pickBody = $picker.Body.GetILProcessor()
            $begin = $picker.Body.Instructions[0]
            $pickBody.InsertBefore($begin, $pickBody.Create($op::Call, $asm.MainModule.ImportReference($observePicker)))
            $pickBody.InsertBefore($begin, $pickBody.Create($op::Brfalse, $begin))
            $pickBody.InsertBefore($begin, $pickBody.Create($op::Ldnull))
            $pickBody.InsertBefore($begin, $pickBody.Create($op::Ret))
            $observe = $observer.MainModule.GetType('DistributionProbe').Methods | Where-Object Name -eq 'Observe'
            $send = $asm.MainModule.GetType('Arcade.Util.UniTaskHelper.UniTaskHelper').Methods | Where-Object Name -eq 'SendWithResultAsync'
            $body = $send.Body.GetILProcessor()
            $first = $send.Body.Instructions[0]
            $body.InsertBefore($first, $body.Create($op::Ldarg_0))
            $body.InsertBefore($first, $body.Create($op::Call, $asm.MainModule.ImportReference($observe)))
        } finally { $observer.Dispose() }
    }
    $asm.Write("$dll.test")
} finally { $asm.Dispose(); $resolver.Dispose() }
[IO.File]::Move("$dll.test", $dll, $true)
