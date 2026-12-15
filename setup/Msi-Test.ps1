# Inspect the linked MSI in read-only mode. Never execute an install sequence.
[CmdletBinding()]param(
    [Parameter(Mandatory)][string]$Work,
    [Parameter(Mandatory)][System.Collections.IDictionary]$Payload
)
$ErrorActionPreference='Stop'
foreach($lib in 'WindowsInstaller','Compression','Compression.Cab'){
    Add-Type -LiteralPath "$Work\wix\Microsoft.Deployment.$lib.dll"
}
function Export-MsiStream([string]$query,[string]$dest){
    $view=$db.OpenView($query)
    try{
        $view.Execute()
        $record=$view.Fetch()
        try{ $record.GetStream(1,$dest) }finally{ $record.Dispose() }
    }finally{$view.Dispose()}
}
$db=[Microsoft.Deployment.WindowsInstaller.Database]::new("$Work\AtmosTemps.msi",[Microsoft.Deployment.WindowsInstaller.DatabaseOpenMode]::ReadOnly)
try{
    if($db.SummaryInfo.Template -ne 'x64;1033' -or $db.ExecutePropertyQuery('ALLUSERS') -ne '1' -or
       $db.ExecutePropertyQuery('ProductName') -cne 'Atmos Temps' -or $db.ExecutePropertyQuery('ProductVersion') -ne '0.2.4' -or
       $db.ExecutePropertyQuery('MSIRESTARTMANAGERCONTROL') -or
       $db.ExecutePropertyQuery('UpgradeCode') -ne '{61D8B857-EED0-4C95-9C62-786DEB1DFF79}' -or
       $db.ExecuteStringQuery('SELECT `ActionProperty` FROM `Upgrade`').Count -ne 2){
        throw 'Unexpected MSI identity, scope, Restart Manager or upgrade configuration.'
    }
    $allowed='AdminExecuteSequence','AdminUISequence','AdvtExecuteSequence','Component','Directory','Feature',
             'FeatureComponents','File','Icon','InstallExecuteSequence','InstallUISequence','LaunchCondition',
             'Media','Property','MsiFileHash','Shortcut','Upgrade','_Validation','AppSearch','Binary','CustomAction',
             'Registry','RegLocator','Signature'
    foreach($table in $db.ExecuteStringQuery('SELECT Name FROM _Tables')){
        if($table -notin $allowed){throw "Unexpected MSI table $table."}
    }
    $secure=$db.ExecutePropertyQuery('SecureCustomProperties').Split(';')
    if($db.ExecuteStringQuery('SELECT `Condition` FROM `LaunchCondition`') -notcontains 'Installed OR DISCLAIMERACK = "1"'){
        throw 'Missing disclaimer acknowledgement condition.'
    }
    foreach($prop in 'INSTALLFOLDER','CALLERSID','DESKTOPSHORTCUT','STARTUPTASK','SAVEDFOLDER','SAVEDDESKTOP','DISCLAIMERACK'){
        if($prop -cnotin $secure){throw "MSI server will not receive $prop."}
    }
    $appId=$Payload['AtmosTemps.exe'].Id
    $appComponent='C'+$appId.Substring(1)
    $links=$db.ExecuteQuery('SELECT `Directory_`,`Name`,`Component_`,`Target`,`WkDir` FROM `Shortcut`')
    if($links.Count -ne 10){throw 'Expected two shortcuts.'}
    for($i=0;$i -lt $links.Count;$i+=5){
        $desktop=$links[$i] -eq 'DesktopFolder'
        if($links[$i] -notin 'DesktopFolder','ProgramMenuFolder' -or
           $links[$i+1].Split('|')[-1] -cne 'Atmos Temps' -or $links[$i+4] -ne 'INSTALLFOLDER' -or
           $links[$i+2] -ne ($desktop ? 'DesktopLink' : $appComponent) -or
           $links[$i+3] -ne ($desktop ? "[#$appId]" : 'Main')){
            throw "Invalid MSI shortcut in $($links[$i])."
        }
    }
    $desktopCondition=$db.ExecuteScalar("SELECT ``Condition`` FROM ``Component`` WHERE ``Component``='DesktopLink'")
    if($desktopCondition -ne 'DESKTOPSHORTCUT = "1" OR (NOT DESKTOPSHORTCUT AND SAVEDDESKTOP)'){
        throw 'The optional desktop shortcut is not conditioned correctly.'
    }
    $registry=$db.ExecuteQuery('SELECT `Root`,`Key`,`Name`,`Value` FROM `Registry`')
    $locators=$db.ExecuteQuery('SELECT `Root`,`Key`,`Name`,`Type` FROM `RegLocator`')
    foreach($values in @($registry,$locators)){
        if($values.Count -ne 8){throw 'Unexpected MSI registration count.'}
        for($i=0;$i -lt 8;$i+=4){
            if($values[$i] -ne 2 -or $values[$i+1] -ne 'Software\AtmosTemps\Standalone' -or
               $values[$i+2] -notin 'DesktopShortcut','InstallFolder'){
                throw 'MSI may only own its two HKLM preference values.'
            }
            $expected=if([object]::ReferenceEquals($values,$locators)){18}
                      elseif($values[$i+2] -eq 'InstallFolder'){'[INSTALLFOLDER]'}else{'1'}
            if($values[$i+3] -ne $expected){throw 'Invalid MSI preference path or registry view.'}
        }
    }

    # Type 2 = embedded EXE. The four transaction actions must also carry
    # InScript + NoImpersonate. Only early, best-effort stops may ignore errors.
    $expectedActions=@{ StopPrevious=66; StopLegacy=66; PrepareLifecycle=3074; RestoreLifecycle=3330;
                       ApplyLifecycle=3074; CleanupLifecycle=3586 }
    $rows=$db.ExecuteQuery('SELECT `Action`,`Type`,`Source`,`Target` FROM `CustomAction`')
    $actions=@{}
    for($i=0;$i -lt $rows.Count;$i+=4){
        $name=$rows[$i]
        $actions[$name]=$rows[$i+3]
        if($rows[$i+1] -eq 51){continue} # A property assignment, no external executable.
        if($rows[$i+2] -cne 'Lifecycle' -or $expectedActions[$name] -ne $rows[$i+1]){
            throw "Unexpected custom action $name."
        }
    }
    $rows=$db.ExecuteQuery('SELECT `Action`,`Sequence`,`Condition` FROM `InstallExecuteSequence`')
    $seq=@{}; $conditions=@{}
    for($i=0;$i -lt $rows.Count;$i+=3){$seq[$rows[$i]]=$rows[$i+1]; $conditions[$rows[$i]]=$rows[$i+2]}
    $last=0
    foreach($step in 'AppSearch','UseInstalledPath','CostInitialize','StopPrevious','FileCost','InstallValidate',
                     'InstallInitialize','RemoveExistingProducts','RestoreLifecycle','PrepareLifecycle','RemoveRegistryValues',
                     'RemoveShortcuts','RemoveFiles','InstallFiles','WriteRegistryValues','ApplyLifecycle','CleanupLifecycle','InstallFinalize'){
        if($seq[$step] -le $last){throw "Missing or out-of-order MSI action $step."}
        $last=$seq[$step]
    }
    if(!$seq.StopLegacy -or $seq.StopLegacy -ge $seq.FileCost -or $actions.UseInstalledPath -ne '[SAVEDFOLDER]' -or
       $actions.SetSTARTUPTASK -ne '1' -or $conditions.SetSTARTUPTASK -cne 'NOT Installed AND NOT STARTUPTASK' -or
       $actions.PrepareLifecycle -cne 'prepare "[INSTALLFOLDER]." "[ProductCode]" "[REMOVE]"' -or
       $actions.SetCALLERSID -ne '[UserSID]' -or $actions.ApplyLifecycle -cne 'apply "[INSTALLFOLDER]." "[ProductCode]" "[CALLERSID]" "[STARTUPTASK]"' -or
       $conditions.ApplyLifecycle -notlike 'NOT (REMOVE~="ALL")*' -or $conditions.PrepareLifecycle -notlike 'REMOVE~="ALL" OR *' -or
       $conditions.PrepareLifecycle -ne $conditions.RestoreLifecycle -or $conditions.PrepareLifecycle -ne $conditions.CleanupLifecycle){
        throw 'Lifecycle rollback, startup or installation root mismatch.'
    }
    Export-MsiStream "SELECT Data FROM ``Binary`` WHERE Name='Lifecycle'" "$Work\embedded-helper.bin"
    if((Get-FileHash -LiteralPath "$Work\embedded-helper.bin").Hash -ne (Get-FileHash -LiteralPath "$Work\..\setup\Lifecycle.exe").Hash){
        throw 'Embedded lifecycle helper mismatch.'
    }

    $folders=@{}
    $rows=$db.ExecuteQuery('SELECT `Directory`,`Directory_Parent`,`DefaultDir` FROM `Directory`')
    for($i=0;$i -lt $rows.Count;$i+=3){
        $folders[$rows[$i]]=@{Parent=$rows[$i+1];Name=$rows[$i+2].Split('|')[-1]}
    }
    if($folders.INSTALLFOLDER.Parent -ne 'ProgramFiles64Folder' -or $folders.INSTALLFOLDER.Name -ne 'Atmos Temps'){
        throw 'Installation folder mismatch.'
    }
    $rows=$db.ExecuteQuery('SELECT `File`.`File`,`File`.`FileName`,`Component`.`Directory_`,`Component`.`Attributes`,`Component`.`KeyPath` FROM `File`,`Component` WHERE `File`.`Component_` = `Component`.`Component`')
    if($rows.Count -ne 5*$Payload.Count -or $db.ExecuteStringQuery('SELECT `Component_` FROM `FeatureComponents`').Count -ne ($Payload.Count+1)){
        throw 'Incorrect number of files or components.'
    }
    for($i=0;$i -lt $rows.Count;$i+=5){
        $path=$rows[$i+1].Split('|')[-1]
        $dir=$rows[$i+2]
        for($depth=0;$dir -ne 'INSTALLFOLDER';$depth++){
            if($depth -gt 3 -or !$folders.ContainsKey($dir)){throw "Invalid target directory $dir"}
            $path=$folders[$dir].Name+'/'+$path
            $dir=$folders[$dir].Parent
        }
        if($Payload[$path].Id -cne $rows[$i] -or $rows[$i] -cne $rows[$i+4] -or $rows[$i+3] -ne 256){
            throw "MSI target path or key mismatch for $path"
        }
    }
    Export-MsiStream "SELECT Data FROM _Streams WHERE Name='Atmos.cab'" "$Work\embedded.cab"
}finally{$db.Dispose()}

$cab=[Microsoft.Deployment.Compression.Cab.CabInfo]::new("$Work\embedded.cab")
$ids=[Collections.Generic.HashSet[string]]::new([string[]]$cab.GetFiles().Name)
if($ids.Count -ne $Payload.Count){throw 'Embedded MSI cabinet has unexpected files.'}
$cab.Unpack("$Work\check")
foreach($file in $Payload.Values){
    if(!$ids.Contains($file.Id) -or (Get-FileHash -LiteralPath "$Work\check\$($file.Id)").Hash -cne $file.Hash){
        throw "Embedded MSI content mismatch for $($file.Id)"
    }
}
Write-Output "Verified x64 MSI scope, shortcuts, upgrades, lifecycle sequence and $($Payload.Count) packaged paths and hashes."
