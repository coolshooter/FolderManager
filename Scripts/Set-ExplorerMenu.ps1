[CmdletBinding(DefaultParameterSetName = 'Register')]
param(
    [Parameter(Mandatory, ParameterSetName = 'Register')]
    [string] $ExecutablePath,

    [Parameter(Mandatory, ParameterSetName = 'Remove')]
    [switch] $Remove
)

$ErrorActionPreference = 'Stop'
$backgroundVerb = 'Software\Classes\Directory\Background\shell\FolderManager.Open'
$verbArguments = @{
    'Software\Classes\Directory\shell\FolderManager.Open' = '%1'
    'Software\Classes\*\shell\FolderManager.Open' = '%1'
    # Avoid ending the quoted argument in a backslash when the folder is a drive root.
    $backgroundVerb = '%V\.'
}
$registry = [Microsoft.Win32.Registry]::CurrentUser

if ($Remove) {
    foreach ($verbPath in $verbArguments.Keys) {
        $registry.DeleteSubKeyTree($verbPath, $false)
    }
    return
}

$executable = Get-Item -LiteralPath $ExecutablePath
if ($executable -isnot [System.IO.FileInfo] -or $executable.Name -ne 'FolderManager.Wpf.exe') {
    throw 'Specify the path to a built or published FolderManager.Wpf.exe.'
}

$icon = '"{0}",0' -f $executable.FullName
foreach ($verbPath in $verbArguments.Keys) {
    $command = '"{0}" --open "{1}"' -f $executable.FullName, $verbArguments[$verbPath]
    $verb = $registry.CreateSubKey($verbPath)
    try {
        $verb.SetValue('MUIVerb', 'Open in Folder Manager')
        $verb.SetValue('Icon', $icon)
        if ($verbPath -ne $backgroundVerb) {
            $verb.SetValue('MultiSelectModel', 'Single')
        }
        $entry = $verb.CreateSubKey('command')
        try {
            $entry.SetValue('', $command)
        }
        finally {
            $entry.Dispose()
        }
    }
    finally {
        $verb.Dispose()
    }
}
