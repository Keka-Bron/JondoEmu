param(
    [string] $DofusClientDirectory = $env:DOFUS_CLIENT_DIR,
    [string] $ModDll
)

$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrWhiteSpace($DofusClientDirectory)) {
    throw 'Pass -DofusClientDirectory or set DOFUS_CLIENT_DIR to an installed 3.8.2.5 client.'
}
$client = [IO.Path]::GetFullPath($DofusClientDirectory)
if (-not $ModDll) {
    $ModDll = Join-Path $PSScriptRoot '../JondoFix/Clients/3.8.2.5/JondoFix.dll'
}
Add-Type -Path (Join-Path $client 'MelonLoader/net6/Mono.Cecil.dll')
$core = [Mono.Cecil.AssemblyDefinition]::ReadAssembly((Join-Path $client 'MelonLoader/Il2CppAssemblies/Il2CppCore.dll'))
$mod = $null
try {
    $mod = [Mono.Cecil.AssemblyDefinition]::ReadAssembly([IO.Path]::GetFullPath($ModDll))
    $state = $core.MainModule.Types | Where-Object FullName -eq 'Il2CppCore.Features.Fight.FightStates.State.FightState'
    $reader = $state.Methods | Where-Object Name -eq 'wip'
    if (-not $reader -or $reader.Parameters.Count -ne 3 -or
        @($reader.Parameters | Where-Object { $_.ParameterType.IsByReference }).Count -or
        ($reader.Parameters.ParameterType.FullName -join ',') -ne 'System.Int64,System.Int32,System.Int64') {
        throw 'Unexpected native halo reader: expected three scalar inputs and no by-ref output.'
    }
    if ($reader.ReturnType.FullName -ne 'Il2CppSystem.Collections.Generic.List`1<Il2CppCore.Features.Fight.FightStates.State.EntityHaloInfo>') {
        throw 'Unexpected native halo reader result.'
    }
    Write-Output 'PASS native reader returns a list without a by-ref structure output'

    $names = $mod.MainModule.Types | Where-Object FullName -eq 'JondoFix.ClientNames'
    $binding = $names.Methods | Where-Object Name -eq 'TryCurrentHalo'
    if (-not $binding -or -not $binding.HasBody) { throw 'Compiled halo binding not found.' }
    $instructions = @($binding.Body.Instructions | Where-Object { $_.Operand -is [Mono.Cecil.MethodReference] })
    $nativeCalls = @($instructions.Operand | Where-Object { $_.DeclaringType.FullName -eq $state.FullName })
    if ($nativeCalls.Count -ne 1 -or $nativeCalls[0].Name -ne 'wip' -or
        @($nativeCalls[0].Parameters | Where-Object { $_.ParameterType.IsByReference }).Count) {
        throw 'Unsafe/unexpected compiled reader: use wip, never win(..., out EntityHaloInfo).'
    }
    Write-Output 'PASS compiled production binding calls wip and never win'

    $count = $instructions | Where-Object { $_.Operand.Name -eq 'get_Count' } | Select-Object -First 1
    $item = $instructions | Where-Object { $_.Operand.Name -eq 'get_Item' } | Select-Object -First 1
    $guards = @($binding.Body.Instructions | Where-Object {
        $count -and $item -and $_.Offset -gt $count.Offset -and $_.Offset -lt $item.Offset -and
        $_.OpCode.FlowControl -eq [Mono.Cecil.Cil.FlowControl]::Cond_Branch
    })
    if (-not $count -or -not $item -or $count.Offset -ge $item.Offset -or -not $guards.Count) {
        throw 'Expected a conditional count check before reading the first list item.'
    }
    Write-Output 'PASS compiled production binding guards the first list item with a count check'
} finally {
    if ($mod) { $mod.Dispose() }
    $core.Dispose()
}
