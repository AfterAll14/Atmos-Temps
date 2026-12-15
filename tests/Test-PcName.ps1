#Requires -Version 7.4
# Exercise the packaged dialog and both renderer paths. No sensors, registry
# writes, live renderer instance or USB access required.
param([string]$App="$PSScriptRoot\..\out\portable",[string]$PreviewFolder)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Windows.Forms
$appPath=(Resolve-Path -LiteralPath $App).Path
$assembly=[Reflection.Assembly]::LoadFile("$appPath\AtmosTemps.dll")
$instance=[Reflection.BindingFlags]'Instance,NonPublic'
$static=[Reflection.BindingFlags]'Static,NonPublic'
$plate=$assembly.GetType('AtmosTemps.NamePlate',$true)
function New-NamePacket([string]$name) {
    $entry=[Activator]::CreateInstance($plate,$instance,$null,[object[]]@($name),$null)
    return ,$plate.GetField('Packet',$instance).GetValue($entry)
}
if($PreviewFolder) {
    $PreviewFolder=[IO.Directory]::CreateDirectory($PreviewFolder).FullName
}

# Exercise the editor with an in-memory callback, including invalid input.
$dialogType=$assembly.GetType('AtmosTemps.NameDialog',$true)
$callback=[Action[object]]{param($p) $script:accepted=$plate.GetProperty('Text',$instance).GetValue($p)}
$initial='Lakeside'
$script:accepted=$null
[Windows.Forms.Application]::EnableVisualStyles()
$icon=[Drawing.Icon]::ExtractAssociatedIcon("$appPath\AtmosTemps.exe")
$dialog=[Activator]::CreateInstance($dialogType,$instance,$null,[object[]]@($icon,$initial,$callback),$null)
try {
    $dialog.StartPosition='Manual'
    $dialog.Location=[Drawing.Point]::new(-30000,-30000)
    $dialog.ShowInTaskbar=$false
    $dialog.Opacity=0
    $dialog.Show()
    $inputBox=$dialogType.GetField('input',$instance).GetValue($dialog)
    if($inputBox.Text -cne $initial -or $inputBox.MaxLength -ne 32){throw 'Bad initial PC name'}
    $inputBox.Text='   '
    if($dialog.AcceptButton.Enabled){throw 'Blank PC name allowed'}
    $inputBox.Text='North Shore'
    if(!$dialog.AcceptButton.Enabled){throw 'Valid title rejected'}
    if($PreviewFolder) {
        $image=[Drawing.Bitmap]::new($dialog.Width,$dialog.Height)
        try {
            $dialog.DrawToBitmap($image,[Drawing.Rectangle]::new([Drawing.Point]::Empty,$dialog.Size))
            $image.Save("$PreviewFolder\name-editor.png",[Drawing.Imaging.ImageFormat]::Png)
        } finally {$image.Dispose()}
    }
    $inputBox.Text='  R&D • Café  '
    $dialog.AcceptButton.PerformClick()
    if($script:accepted -cne 'R&D • Café'){throw 'The title was not saved intact'}
} finally {$dialog.Dispose();$icon.Dispose()}

$type=$assembly.GetType('AtmosTemps.RenderChoices',$true)
$catalog=$type.GetProperty('Current',$static).GetValue($null)
$map=$type.GetProperty('Map',$instance).GetValue($catalog)
$choices=$type.GetField('Options',$instance).GetValue($catalog)
$info=[Diagnostics.ProcessStartInfo]::new("$appPath\Lakeside\node.exe")
$info.WorkingDirectory="$appPath\Lakeside"
$info.UseShellExecute=$false
$info.CreateNoWindow=$true
$info.RedirectStandardInput=$info.RedirectStandardOutput=$true
$info.Arguments="--no-global-search-paths native.cjs --controls --device=0 --angle=0 --adapters=$map"
$renderer=[Diagnostics.Process]::Start($info)
try {
    $tx=$renderer.StandardInput.BaseStream
    $rx=$renderer.StandardOutput.BaseStream
    $header=[byte[]]::new(12)
    $rx.ReadExactly($header,0,6)
    if([Text.Encoding]::ASCII.GetString($header,0,5) -ne 'READY'){throw 'Renderer handshake failed'}
    $samples=@('NORTH SHORE','I',('W'*32),'東京の空','Café 21','Aurora 7')
    foreach($choice in $choices) {
        $code=$choice.Code
        $areas=@()
        for($n=0;$n -lt $samples.Count;$n++) {
            $packet=New-NamePacket $samples[$n]
            # Split the packet across arbitrary pipe boundaries.
            $tx.Write($packet,0,17)
            $tx.Write($packet,17,$packet.Length-17)
            $tx.Write([Text.Encoding]::ASCII.GetBytes("$code 37 25"+[char]10))
            $tx.Flush()
            $rx.ReadExactly($header)
            $size=[BitConverter]::ToInt32($header)
            if($size -lt 1000 -or $size -gt 200000 -or $header[8] -ne 37 -or $header[9] -ne 25 -or
               $header[11] -ne $code){throw "Bad frame or fallback on $($choice.Label)"}
            $bytes=[byte[]]::new($size)
            $rx.ReadExactly($bytes)
            if($PreviewFolder){[IO.File]::WriteAllBytes("$PreviewFolder\frame-$code-$n.jpg",$bytes)}
            $stream=[IO.MemoryStream]::new($bytes)
            $frame=[Drawing.Bitmap]::new($stream)
            try {
                $white=0
                for($y=21;$y -lt 65;$y++) {
                    for($x=116;$x -lt 364;$x++) {
                        $pixel=$frame.GetPixel($x,$y)
                        if($pixel.R -gt 210 -and $pixel.G -gt 210 -and $pixel.B -gt 210){$white++}
                    }
                }
                $areas+=$white
            } finally {$frame.Dispose();$stream.Dispose()}
        }
        if($areas[0] -lt $areas[1]+200 -or $areas[2] -lt $areas[1]+300 -or ($areas -contains 0)){
            throw "Header did not update independently of temperatures on $($choice.Label) ($areas)"
        }
        "$($choice.Label) passed $($samples.Count) title changes on a single renderer with fixed readings."
    }
    $tx.Write([Text.Encoding]::ASCII.GetBytes('stop'+[char]10))
    $tx.Close()
    if(!$renderer.WaitForExit(3000) -or $renderer.ExitCode){throw 'Renderer shutdown failed'}
} finally {
    if(!$renderer.HasExited){$renderer.Kill()}
    $renderer.Dispose()
}
