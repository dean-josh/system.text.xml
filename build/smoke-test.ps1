#Requires -Version 7
<#
.SYNOPSIS
  Uses the packed packages as a consumer would: a new project with XmlNext.Text.Xml and XmlNext.Text.Xml.Build generates a
  model from a schema at build time, serializes it with the source-generated context (the generator ships in the
  XmlNext.Text.Xml package) and through XmlContent (XmlNext.Text.Xml.Http), and the dotnet-xmlgen tool installs and runs.

.EXAMPLE
  ./build/pack.ps1; ./build/smoke-test.ps1
#>
param(
    [string] $Packages = (Join-Path $PSScriptRoot '..' 'artifacts' 'packages'),
    [string] $PackageIdBase = 'XmlNext.Text.Xml',
    [string] $ToolPackageId = 'XmlNext.dotnet-xmlgen'
)

$ErrorActionPreference = 'Stop'
$Packages = (Resolve-Path $Packages).Path
$id = $PackageIdBase
$package = Get-ChildItem $Packages -Filter "$id.*.nupkg" |
    Where-Object { $_.Name -match ('^' + [regex]::Escape($id) + '\.(\d[^\\/]*)\.nupkg$') } | Select-Object -First 1
if (-not $package) { throw "No $id package in $Packages." }
$null = $package.Name -match ('^' + [regex]::Escape($id) + '\.(\d[^\\/]*)\.nupkg$')
$version = $Matches[1]
Write-Host "Smoke test of $id $version"

$work = Join-Path ([IO.Path]::GetTempPath()) ('xml-smoke-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null
try {
    # The local packages first; a private package cache, so a rebuilt package of the same version is used.
    @"
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <config><add key="globalPackagesFolder" value="$work/.packages" /></config>
  <packageSources>
    <clear />
    <add key="local" value="$Packages" />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
</configuration>
"@ | Set-Content (Join-Path $work 'nuget.config')

    @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFrameworks>net10.0;net11.0</TargetFrameworks>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="$id" Version="$version" />
    <PackageReference Include="$PackageIdBase.Http" Version="$version" />
    <PackageReference Include="$PackageIdBase.Build" Version="$version" PrivateAssets="all" />
    <XmlSchema Include="order.xsd" Namespace="Smoke" />
  </ItemGroup>
</Project>
"@ | Set-Content (Join-Path $work 'Smoke.csproj')

    @'
<xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema" xmlns="urn:smoke" targetNamespace="urn:smoke" elementFormDefault="qualified">
  <xs:element name="order">
    <xs:complexType>
      <xs:sequence>
        <xs:element name="customer" type="xs:string"/>
        <xs:element name="quantity" type="xs:int" minOccurs="0"/>
      </xs:sequence>
      <xs:attribute name="id" type="xs:int" use="required"/>
    </xs:complexType>
  </xs:element>
</xs:schema>
'@ | Set-Content (Join-Path $work 'order.xsd')

    @'
using System.Net.Http.Xml;
using XmlNext.Text.Xml;
using Smoke;

var order = new Order { Id = 7, Customer = "Contoso", Quantity = 2 };
string xml = XmlSerializer.Serialize(order, SmokeXmlContext.Default.Order);
Order read = XmlSerializer.Deserialize(xml, SmokeXmlContext.Default.Order)!;
if (read.Id != 7 || read.Customer != "Contoso" || read.Quantity != 2)
{
    Console.Error.WriteLine("Round trip failed: " + xml);
    return 1;
}

// XmlNext.Text.Xml.Http: XmlContent writes what the serializer writes, and ReadFromXmlAsync reads it back.
using var content = XmlContent.Create(order, SmokeXmlContext.Default.Order);
string body = await content.ReadAsStringAsync();
using var received = XmlContent.Create(order, SmokeXmlContext.Default.Order);
Order? fromContent = await received.ReadFromXmlAsync(SmokeXmlContext.Default.Order);
if (fromContent?.Customer != "Contoso" || body != xml)
{
    Console.Error.WriteLine("XmlContent round trip failed.");
    return 1;
}

Console.WriteLine(xml);
Console.WriteLine("OK");
return 0;
'@ | Set-Content (Join-Path $work 'Program.cs')

    Write-Host '--- build and run (XmlNext.Text.Xml.Build generates the model; the source generator its context)'
    foreach ($framework in 'net10.0', 'net11.0') {
        Write-Host "    ($framework)"
        dotnet run --project (Join-Path $work 'Smoke.csproj') -c Release -f $framework
        if ($LASTEXITCODE -ne 0) { throw "The smoke project failed on $framework ($LASTEXITCODE)." }
    }

    Write-Host '--- dotnet-xmlgen'
    $tools = Join-Path $work 'tools'
    dotnet tool install $ToolPackageId --version $version --tool-path $tools --add-source $Packages --configfile (Join-Path $work 'nuget.config')
    if ($LASTEXITCODE -ne 0) { throw 'dotnet-xmlgen did not install.' }
    $generated = Join-Path $work 'generated' 'Order.cs'
    & (Join-Path $tools 'dotnet-xmlgen') (Join-Path $work 'order.xsd') -o $generated -n Smoke.Tool
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path $generated)) { throw 'dotnet-xmlgen did not generate the model.' }
    Write-Host 'Smoke test passed.'
}
finally {
    Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
}
