#Requires -Version 7.0
# Copyright (c) Zongsoft Studio. All rights reserved. Licensed under the MIT License.

<#
.SYNOPSIS
使用本地的 Core、Data、SQLite 候选包还原报表解决方案，校验实际还原的包。
.DESCRIPTION
候选版本取自 Directory.Packages.props。其它依赖默认从本机 NuGet 包目录还原。
此命令只用于发布前验证。常规构建直接使用已配置的 NuGet 源。
#>
[CmdletBinding()]
param(
	[string]$Framework = (Join-Path $PSScriptRoot '../../framework'),
	[string]$PackageSource = ($env:NUGET_PACKAGES ?? (Join-Path $HOME '.nuget/packages')),
	[string]$PackageDirectory
)

$ErrorActionPreference = 'Stop'
$root = (Get-Item -LiteralPath (Join-Path $PSScriptRoot '..')).FullName
$packages = ([xml](Get-Content -LiteralPath (Join-Path $root 'Directory.Packages.props') -Raw)).Project.ItemGroup.PackageVersion
if(!$PackageDirectory) {
	$core = ($packages | Where-Object Include -eq 'Zongsoft.Core').Version.Trim('[]')
	$PackageDirectory = Join-Path $Framework "artifacts/nuget/transactions-$core"
}

$hashes = @{}
foreach($id in 'Zongsoft.Core', 'Zongsoft.Data', 'Zongsoft.Data.SQLite') {
	$version = ($packages | Where-Object Include -eq $id).Version
	if($version -notmatch '^\[(\d+\.\d+\.\d+)\]$') {
		throw "Expected an exact release version for $id in Directory.Packages.props."
	}

	$version = $Matches[1]
	$name = "$id.$version.nupkg"
	$relative = "$id/$version/$name".ToLowerInvariant()
	$hashes[$relative] = (Get-FileHash -LiteralPath (Join-Path $PackageDirectory $name) -Algorithm SHA256).Hash
}

# 使用独立的包目录，避免候选包与已发布的同版本包共用缓存。
$cache = Join-Path $root 'obj/framework-packages'
dotnet restore (Join-Path $root 'Zongsoft.Reporting.slnx') --force --packages $cache --source $PackageDirectory --source $PackageSource
if($LASTEXITCODE) {
	throw "dotnet restore failed with exit code $LASTEXITCODE."
}

foreach($relative in $hashes.Keys) {
	$path = Join-Path $cache $relative
	if((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $hashes[$relative]) {
		throw "Package mismatch at $path. Restore in a clean workspace."
	}

	Write-Output "$relative SHA256 $($hashes[$relative])"
}
