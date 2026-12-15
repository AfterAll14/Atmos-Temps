#Requires -Version 7.4
# Exercise the packaged app's dialog without sensors, USB, UAC or preference writes.
param([string]$App="$PSScriptRoot\..\out\portable",[string]$PreviewFolder)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Windows.Forms
$path=(Resolve-Path -LiteralPath $App).Path
$assembly=[Reflection.Assembly]::LoadFile("$path\AtmosTemps.dll")
$notice=$assembly.GetType('ProjectNotice',$true)
$first=$assembly.GetType('AtmosTemps.FirstRun',$true)
$static=[Reflection.BindingFlags]'Static,NonPublic'
$instance=[Reflection.BindingFlags]'Instance,NonPublic'
foreach($name in 'LICENSE.txt','DISCLAIMER.txt'){
    $reader=[IO.StreamReader]::new($assembly.GetManifestResourceStream($name))
    try {
        $body=$reader.ReadToEnd()
        if($body -cne [IO.File]::ReadAllText("$path\$name") -or
           $body -cne [IO.File]::ReadAllText("$PSScriptRoot\..\$name")){
            throw "Source, package and executable must agree on $name"
        }
    }finally{$reader.Dispose()}
}
$revision=$notice.GetField('Revision',$static).GetValue($null)
$disclaimer=$notice.GetField('Disclaimer',$static).GetValue($null)
$readme=[IO.File]::ReadAllText("$PSScriptRoot\..\README.md")
if(!$readme.Replace("`r",'').Contains($disclaimer.Replace("`r",''))){
    throw 'Keep the README disclaimer in sync with DISCLAIMER.txt'
}
$key=$notice.GetMethod('Setting',$static)
if($key.Invoke($null,@($true)) -eq $key.Invoke($null,@($false))){
    throw 'Installed and portable acknowledgements must be stored separately'
}
$bytes=[Text.Encoding]::UTF8.GetBytes($disclaimer)
if($revision -cne [Convert]::ToBase64String([Security.Cryptography.SHA256]::HashData($bytes))){
    throw 'A change in the disclaimer must trigger a new review'
}
$review=$first.GetMethod('Review',$static)
$script:requests=0
$script:writes=0
$script:answer=$false
$ask=[Func[bool]]{$script:requests++; return $script:answer}
$save=[Action]{$script:writes++}
if($review.Invoke($null,@($null,$ask,$save)) -or $script:writes -ne 0){throw 'Cancellation persisted'}
$script:answer=$true
if(!$review.Invoke($null,@($null,$ask,$save)) -or $script:writes -ne 1){throw 'First launch did not save'}
if(!$review.Invoke($null,@($revision,$ask,$save)) -or $script:requests -ne 2 -or $script:writes -ne 1){
    throw 'An unchanged notice prompted twice'
}
if(!$review.Invoke($null,@('earlier',$ask,$save)) -or $script:requests -ne 3 -or $script:writes -ne 2){
    throw 'Old acknowledgement was accepted'
}
[Windows.Forms.Application]::EnableVisualStyles()
foreach($accept in $false,$true){
    $dialog=[Activator]::CreateInstance($first,$instance,$null,@(),$null)
    try{
        $dialog.ShowInTaskbar=$false
        $dialog.StartPosition='Manual'
        $dialog.Location=[Drawing.Point]::new(-30000,-30000)
        $dialog.Opacity=0
        $dialog.Show()
        $box=$dialog.Controls.Find('Acknowledge',$true)[0]
        $text=$dialog.Controls.Find('Disclaimer',$true)[0]
        $dialog.AcceptButton.PerformClick()
        if(!$box.Visible -or $box.Checked -or $dialog.AcceptButton.Enabled -or
           !$text.ReadOnly -or $text.Text -cne $disclaimer -or $dialog.DialogResult -ne 'None'){
            throw 'Unchecked first-run dialog allowed or missing disclaimer'
        }
        if($PreviewFolder -and !$accept){
            [void][IO.Directory]::CreateDirectory($PreviewFolder)
            $image=[Drawing.Bitmap]::new($dialog.Width,$dialog.Height)
            try{
                $dialog.DrawToBitmap($image,[Drawing.Rectangle]::new([Drawing.Point]::Empty,$dialog.Size))
                $image.Save("$PreviewFolder\first-run.png",[Drawing.Imaging.ImageFormat]::Png)
            }finally{$image.Dispose()}
        }
        $box.Checked=$true
        if(!$dialog.AcceptButton.Enabled){throw 'Acknowledgement did not enable Continue'}
        $box.Checked=$false
        if($dialog.AcceptButton.Enabled){throw 'Clearing the box still allowed launch'}
        if($accept){
            $box.Checked=$true
            $dialog.AcceptButton.PerformClick()
            if($dialog.DialogResult -ne 'OK'){throw 'Continue failed'}
        }else{
            $dialog.CancelButton.PerformClick()
            if($dialog.DialogResult -ne 'Cancel'){throw 'Cancel failed'}
        }
    }finally{$dialog.Dispose()}
}
'Passed notice text, first launch, continue, cancellation, repeat launch and changed disclaimer checks.'
