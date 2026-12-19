param(
    [string]$Project = (Join-Path (Split-Path $PSScriptRoot -Parent) 'Assembly-CSharp.csproj'),
    [string]$Roslyn = 'C:/Users/dream/Downloads/6000.6.0f1/Editor/Data/DotNetSdk/sdk/8.0.318/Roslyn/bincore'
)

$ErrorActionPreference = 'Stop'
Add-Type -Path "$Roslyn/Microsoft.CodeAnalysis.dll"
Add-Type -Path "$Roslyn/Microsoft.CodeAnalysis.CSharp.dll"
$root = Split-Path $Project -Parent
[xml]$xml = Get-Content $Project -Raw
$ns = New-Object System.Xml.XmlNamespaceManager($xml.NameTable)
$ns.AddNamespace('m', 'http://schemas.microsoft.com/developer/msbuild/2003')
$sources = @($xml.SelectNodes('//m:Compile', $ns) | ForEach-Object { Join-Path $root $_.Include } | Where-Object { Test-Path $_ })
$sources += @('FishScoopRules.cs', 'FishScoopModel.cs', 'FishScoopPresenter.cs') | ForEach-Object { Join-Path $root "Assets/_Project/Scripts/Fishing/$_" }
$sources = $sources | ForEach-Object { [IO.Path]::GetFullPath($_) } | Select-Object -Unique

$references = @{}
foreach ($node in $xml.SelectNodes('//m:Reference/m:HintPath', $ns)) {
    $path = $node.InnerText
    if (Test-Path $path) {
        $name = [IO.Path]::GetFileName($path)
        if (-not $references.ContainsKey($name)) { $references[$name] = [Microsoft.CodeAnalysis.MetadataReference]::CreateFromFile($path) }
    }
}
foreach ($name in @('FMODUnity.dll', 'Assembly-CSharp-firstpass.dll')) {
    $path = Join-Path $root "Library/ScriptAssemblies/$name"
    if ((Test-Path $path) -and -not $references.ContainsKey($name)) {
        $references[$name] = [Microsoft.CodeAnalysis.MetadataReference]::CreateFromFile($path)
    }
}

$defines = $xml.SelectSingleNode('//m:DefineConstants', $ns).InnerText.Split(';')
$options = [Microsoft.CodeAnalysis.CSharp.CSharpParseOptions]::Default.WithLanguageVersion([Microsoft.CodeAnalysis.CSharp.LanguageVersion]::CSharp9).WithPreprocessorSymbols([string[]]$defines)
$trees = [System.Collections.Generic.List[Microsoft.CodeAnalysis.SyntaxTree]]::new()
foreach ($path in $sources) {
    $trees.Add([Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText([IO.File]::ReadAllText($path), $options, $path))
}
$compilation = [Microsoft.CodeAnalysis.CSharp.CSharpCompilation]::Create('Assembly-CSharp', $trees,
    [Microsoft.CodeAnalysis.MetadataReference[]]@($references.Values),
    [Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions]::new([Microsoft.CodeAnalysis.OutputKind]::DynamicallyLinkedLibrary))
$errors = @($compilation.GetDiagnostics() | Where-Object { $_.Severity -eq [Microsoft.CodeAnalysis.DiagnosticSeverity]::Error })
if ($errors.Count -gt 0) {
    $errors | ForEach-Object { Write-Output $_.ToString() }
    throw "Offline compilation found $($errors.Count) errors"
}
Write-Output "PASS: offline C# compilation ($($sources.Count) sources)"
