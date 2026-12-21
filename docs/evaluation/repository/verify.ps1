# Copyright (c) Zongsoft Studio. All rights reserved. Licensed under the MIT License.
# Run only with the disposable databases created by servers.mjs.
[CmdletBinding()]
param(
	[switch]$Servers,
	[switch]$Reading,
	[switch]$Provider,
	[switch]$Runs,
	[string]$RunFramework,
	[string]$CoreAssembly,
	[string]$DataAssembly
)

$ErrorActionPreference = 'Stop'
if($RunFramework -and (!$Runs -or $CoreAssembly -or $DataAssembly)) { throw 'Use -RunFramework with -Runs and without assembly overrides.' }
if($Runs -and ($Provider -or $Reading)) { throw 'Use -Runs independently or with -Servers.' }
if($Provider -and ($Servers -or $Reading)) { throw 'Use -Provider for the isolated SQLite lifetime checks only.' }
if($Servers -and !$Runs -and !$Reading) { throw 'Use -Servers only with -Reading or -Runs.' }
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../..'))
$parent = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$leaf = 'reporting-access-' + [Guid]::NewGuid().ToString('N')
$output = [IO.Path]::GetFullPath((Join-Path $parent $leaf))

if($CoreAssembly) {
	$CoreAssembly = (Resolve-Path -LiteralPath $CoreAssembly).Path
	if([Reflection.AssemblyName]::GetAssemblyName($CoreAssembly).Name -ne 'Zongsoft.Core') {
		throw 'Expected a Zongsoft.Core assembly.'
	}
}

if($DataAssembly) {
	$DataAssembly = (Resolve-Path -LiteralPath $DataAssembly).Path
	if([Reflection.AssemblyName]::GetAssemblyName($DataAssembly).Name -ne 'Zongsoft.Data') {
		throw 'Expected a Zongsoft.Data assembly.'
	}
}

New-Item -ItemType Directory -Path $output | Out-Null
Push-Location -LiteralPath $root
try {
	$project = if($Runs) { 'docs/evaluation/runs/RunChecks.cs' } else { 'docs/evaluation/publication/PublicationChecks.csproj' }
	if(!$Runs) {
		dotnet build $project -c Release -o $output -v:q -p:NuGetAudit=false -p:GeneratePackageOnBuild=false
	} else {
		$arguments = @()
		if($RunFramework) {
			$directory = (Resolve-Path -LiteralPath $RunFramework).Path
			$targets = (Resolve-Path -LiteralPath 'docs/evaluation/runs/RunChecks.Local.targets').Path
			$arguments = @("-p:RunFramework=$directory", "-p:CustomAfterMicrosoftCommonTargets=$targets")
		}
		dotnet build $project --no-incremental -c Release -o $output -v:q @arguments -p:NuGetAudit=false -p:GeneratePackageOnBuild=false -p:ManagePackageVersionsCentrally=false -p:ImportDirectoryBuildProps=false -p:ImportDirectoryBuildTargets=false
	}
	if($LASTEXITCODE) { throw 'Build failed.' }

	if($CoreAssembly) {
		# Test the local build only in this process's isolated directory.
		Copy-Item -LiteralPath $CoreAssembly -Destination (Join-Path $output 'Zongsoft.Core.dll') -Force
		Write-Output ('Core override SHA256 ' + (Get-FileHash -LiteralPath (Join-Path $output 'Zongsoft.Core.dll') -Algorithm SHA256).Hash)
	}

	if($DataAssembly) {
		Copy-Item -LiteralPath $DataAssembly -Destination (Join-Path $output 'Zongsoft.Data.dll') -Force
		Write-Output ('Data override SHA256 ' + (Get-FileHash -LiteralPath (Join-Path $output 'Zongsoft.Data.dll') -Algorithm SHA256).Hash)
	}

	$program = Join-Path $output ([IO.Path]::GetFileNameWithoutExtension($project) + '.dll')
	if($Provider) {
		dotnet $program provider
	} elseif($Reading) {
		dotnet $program named
		if($LASTEXITCODE) { throw 'Publication descriptor checks failed.' }
		dotnet $program sqlite
	} else {
		dotnet $program
	}
	if($LASTEXITCODE) { throw 'SQLite check failed.' }

	if($Servers) {
		node docs/evaluation/repository/servers.mjs $program
		if($LASTEXITCODE) { throw 'Server checks failed.' }
	}
}
finally {
	Pop-Location
	$resolved = (Resolve-Path -LiteralPath $output).Path
	if($resolved -ne $output -or (Split-Path -Path $resolved -Leaf) -ne $leaf -or
		[IO.Path]::GetFullPath((Join-Path $parent $leaf)) -ne $resolved -or
		((Get-Item -LiteralPath $resolved).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
		throw 'Unexpected temporary directory.'
	}
	Remove-Item -LiteralPath $resolved -Recurse -Force
}
