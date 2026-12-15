$ErrorActionPreference='Stop'
Add-Type -Path @("$PSScriptRoot\..\src\App\RenderChoices.cs","$PSScriptRoot\RenderChoicesTest.cs")
[AtmosTemps.RenderChoicesTest]::Run()
'Renderer selection tests passed.'
