$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)

$target = $env:TARGET_DIR
function Save-MapJson([string]$path, [string]$value) {
    $value | ConvertFrom-Json -ErrorAction Stop | Out-Null
    $id = [Guid]::NewGuid().ToString('N')
    $tmp = "$path.launcher-$id.tmp"
    try {
        [IO.File]::WriteAllText($tmp, $value, (New-Object System.Text.UTF8Encoding($false)))
        [IO.File]::Replace($tmp, $path, "$path.backup-$id")
    } finally { if (Test-Path -LiteralPath $tmp) { Remove-Item -LiteralPath $tmp -Force } }
}


function Restore-Unicode {
    param([string]$text)
    return [regex]::Replace($text, '\\u([0-9a-fA-F]{4})', {
        param($m) [char][int]::Parse($m.Groups[1].Value, 'HexNumber')
    })
}

function Process-Replace {
    param([string]$Folder)
    $infoPath = Join-Path $Folder "Info.dat"
    if (-not (Test-Path -LiteralPath $infoPath)) { return $false }
    if ((Get-Item -LiteralPath $infoPath).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Info.dat is a link" }
    $folderName = Split-Path $Folder -Leaf
    $syncedFilesCount = 0
    $totalFilesProcessed = 0

    try {
        $infoJson = Get-Content -LiteralPath $infoPath -Raw -Encoding UTF8 | ConvertFrom-Json
        if ($null -eq $infoJson._difficultyBeatmapSets) { throw "Unsupported Info.dat format" }
        $infoChanged = $false

        # [初期設定] Standard全難易度のNJSを12へ統一。
        if ($null -ne $infoJson._difficultyBeatmapSets) {
            foreach ($set in $infoJson._difficultyBeatmapSets) {
                if ([string]$set._beatmapCharacteristicName -ne 'Standard') { continue }
                foreach ($map in @($set._difficultyBeatmaps)) {
                    if ([double]$map._noteJumpMovementSpeed -ne 12.0) {
                        $map._noteJumpMovementSpeed = 12
                        $infoChanged = $true
                    }
                }
            }
        }

        # [初期設定] 1 BATで選んだステージをInfo.datへ保存。0は変更しない。
        $envChoice = [string]$env:ENV_CHOICE
        $newEnvironment = $null
        if ($envChoice -eq '1') { $newEnvironment = 'BillieEnvironment' }
        elseif ($envChoice -eq '2') { $newEnvironment = 'DragonsEnvironment' }
        elseif ($envChoice -eq '3') { $newEnvironment = 'GagaEnvironment' }
        if ($null -ne $newEnvironment -and [string]$infoJson._environmentName -ne $newEnvironment) {
            $infoJson._environmentName = $newEnvironment
            $infoChanged = $true
        }

        $bpm = if ($null -ne $infoJson._beatsPerMinute) { [double]$infoJson._beatsPerMinute } else { 120.0 }
        $cutoffBeat = (40.0 / 60.0) * $bpm

        $beatmapFiles = @()
        if ($null -ne $infoJson._difficultyBeatmapSets) {
            foreach ($set in $infoJson._difficultyBeatmapSets) {
                foreach ($map in $set._difficultyBeatmaps) {
                    # Easy / Normal は無加工バックアップなので位置BATでは触らない。
                    if ([string]$map._difficulty -in @('Easy','Normal')) { continue }
                    $beatmapFiles += $map._beatmapFilename
                }
            }
        }

        foreach ($file in ($beatmapFiles | Select-Object -Unique)) {
            $mapPath = Join-Path $Folder $file
            if (-not (Test-Path -LiteralPath $mapPath)) { continue }
            if ([IO.Path]::GetFileName($file) -ne $file -or ((Get-Item -LiteralPath $mapPath).Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw "Invalid beatmap path: $file" }
            $totalFilesProcessed++

            $rawJson = Get-Content -LiteralPath $mapPath -Raw -Encoding UTF8
            $mapData = $rawJson | ConvertFrom-Json
            
            # 何かしら変更を受けたノーツを、同じノーツは1回だけ数える
            $changedNotes = New-Object 'System.Collections.Generic.HashSet[object]'
            $hasChanges = $false

            if ($null -ne $mapData._notes) {
                $finalNotes = New-Object System.Collections.ArrayList
                $bookmarksToAdd = New-Object System.Collections.ArrayList

                $sortedNotes = @($mapData._notes | Sort-Object _time)

                # [DOT 前処理]
                # ドット(8)は「一旦」下方向(1)へするだけ。
                # 以降は通常ノーツとして既存ルールに参加し、
                # 後段で上/下どちらへ変わっても、その結果をそのまま採用する。
                foreach ($dotNote in $sortedNotes) {
                    if (($dotNote._type -eq 0 -or $dotNote._type -eq 1) -and [int]$dotNote._cutDirection -eq 8) {
                        $dotNote._cutDirection = 1
                        [void]$changedNotes.Add($dotNote)
                        $hasChanges = $true
                    }
                }

                for ($i = 0; $i -lt $sortedNotes.Count; $i++) {
                    $current = $sortedNotes[$i]
                    if ($current._type -eq 0 -and $current._lineIndex -eq 2) {
                        for ($j = $i + 1; $j -lt $sortedNotes.Count; $j++) {
                            $next = $sortedNotes[$j]
                            if ($next._time - $current._time -gt 0.25) { break }
                            
                            if ($next._type -eq 0 -and $next._lineIndex -eq 0) {
                                $current._lineIndex = 1
                                [void]$changedNotes.Add($current)
                                $hasChanges = $true
                                $bm = New-Object PSObject -Property @{ _time = [double]$current._time; _name = "[MOV] R2 > 1"; _color = @(1, 1, 1) }
                                [void]$bookmarksToAdd.Add($bm)
                                break
                            }
                        }
                    } 
                    elseif ($current._type -eq 1 -and $current._lineIndex -eq 1) {
                        for ($j = $i + 1; $j -lt $sortedNotes.Count; $j++) {
                            $next = $sortedNotes[$j]
                            if ($next._time - $current._time -gt 0.25) { break }
                            
                            if ($next._type -eq 1 -and $next._lineIndex -eq 3) {
                                $current._lineIndex = 2
                                [void]$changedNotes.Add($current)
                                $hasChanges = $true
                                $bm = New-Object PSObject -Property @{ _time = [double]$current._time; _name = "[MOV] B1 > 2"; _color = @(1, 1, 1) }
                                [void]$bookmarksToAdd.Add($bm)
                                break
                            }
                        }
                    }

                    if ($current._lineIndex -eq 1 -or $current._lineIndex -eq 2) {
                        for ($j = $i + 1; $j -lt $sortedNotes.Count; $j++) {
                            $next = $sortedNotes[$j]
                            if ($next._time - $current._time -gt 0.25) { break }
                            
                            if ($next._lineIndex -eq $current._lineIndex) {
                                if (($current._type -eq 0 -and $next._type -eq 1) -or ($current._type -eq 1 -and $next._type -eq 0)) {
                                    # [MEM] はブックマーク追加だけなので Modified Notes には数えない
                                    $bm = New-Object PSObject -Property @{ _time = [double]$current._time; _name = "[MEM] 連続ノーツ"; _color = @(1, 0, 0) }
                                    [void]$bookmarksToAdd.Add($bm)
                                    $hasChanges = $true
                                }
                                break
                            }
                        }
                    }
                }

                $timeGroups = [ordered]@{}
                foreach ($note in $sortedNotes) {
                    $tKey = [math]::Round($note._time, 3).ToString()
                    if (-not $timeGroups.Contains($tKey)) {
                        $timeGroups[$tKey] = New-Object System.Collections.ArrayList
                    }
                    [void]$timeGroups[$tKey].Add($note)
                }

                $lastRedDir = -1; $lastRedLane = -1
                $lastBlueDir = -1; $lastBlueLane = -1

                function Process-Stack($notes) {
                    $survivor = $null
                    $deletedNotes = @()
                    if ($notes.Count -ge 2) {
                        $l0 = @($notes | Where-Object { $_._lineLayer -eq 0 })
                        $lHigh = @($notes | Where-Object { $_._lineLayer -gt 0 })
                        if ($l0.Count -gt 0) { $survivor = $l0[0] }
                        else { $survivor = $lHigh[0] }
                        $deletedNotes = @($notes | Where-Object { $_ -ne $survivor })
                    } elseif ($notes.Count -eq 1) {
                        $survivor = $notes[0]
                    }
                    return @{ Survivor = $survivor; DeletedNotes = $deletedNotes; DeletedCount = $deletedNotes.Count }
                }

                foreach ($tKey in $timeGroups.Keys) {
                    $group = $timeGroups[$tKey]
                    
                    $r0 = @($group | Where-Object { $_._type -eq 0 -and $_._lineIndex -eq 0 })
                    $b1 = @($group | Where-Object { $_._type -eq 1 -and $_._lineIndex -eq 1 })
                    if ($r0.Count -gt 0 -and $b1.Count -gt 0) {
                        $group = @($group | Where-Object { $_ -ne $b1[0] })
                        [void]$changedNotes.Add($b1[0])
                        $hasChanges = $true
                        $bm = New-Object PSObject -Property @{ _time = [double]$tKey; _name = "[DEL] R0+B1 LR"; _color = @(1, 1, 1) }
                        [void]$bookmarksToAdd.Add($bm)
                    }

                    $r2 = @($group | Where-Object { $_._type -eq 0 -and $_._lineIndex -eq 2 })
                    $b3 = @($group | Where-Object { $_._type -eq 1 -and $_._lineIndex -eq 3 })
                    if ($r2.Count -gt 0 -and $b3.Count -gt 0) {
                        $group = @($group | Where-Object { $_ -ne $r2[0] })
                        [void]$changedNotes.Add($r2[0])
                        $hasChanges = $true
                        $bm = New-Object PSObject -Property @{ _time = [double]$tKey; _name = "[DEL] R2+B3 LR"; _color = @(1, 1, 1) }
                        [void]$bookmarksToAdd.Add($bm)
                    }

                    # レーン移動処理（赤3→1、青0→2）
                    foreach ($note in $group) {
                        if ($note._type -eq 0 -and $note._lineIndex -eq 3) {
                            $note._lineIndex = 1
                            [void]$changedNotes.Add($note)
                            $hasChanges = $true
                        } elseif ($note._type -eq 1 -and $note._lineIndex -eq 0) {
                            $note._lineIndex = 2
                            [void]$changedNotes.Add($note)
                            $hasChanges = $true
                        }
                    }

                    # 赤1 ＆ 青2：片側だけが上方向(0/4/5)なら、その上方向ノーツを削除
                    # 両方とも上方向、または両方とも上方向でない場合は何もしない
                    $red1 = $group | Where-Object { $_._type -eq 0 -and $_._lineIndex -eq 1 } | Select-Object -First 1
                    $blue2 = $group | Where-Object { $_._type -eq 1 -and $_._lineIndex -eq 2 } | Select-Object -First 1

                    if ($null -ne $red1 -and $null -ne $blue2) {
                        $rDir = [int]$red1._cutDirection
                        $bDir = [int]$blue2._cutDirection
                        $isRedUp  = ($rDir -in 0,4,5)
                        $isBlueUp = ($bDir -in 0,4,5)

                        $removeTarget = $null
                        if ($isRedUp -xor $isBlueUp) {
                            if ($isRedUp) { $removeTarget = $red1 }
                            else { $removeTarget = $blue2 }
                        }

                        if ($null -ne $removeTarget) {
                            $group = @($group | Where-Object { $_ -ne $removeTarget })
                            [void]$changedNotes.Add($removeTarget)
                            $hasChanges = $true
                            $bm = New-Object PSObject -Property @{ _time = [double]$tKey; _name = "[DEL] R1/B2 Up"; _color = @(1, 1, 1) }
                            [void]$bookmarksToAdd.Add($bm)
                        }
                    }

                    $redNotes = @($group | Where-Object { $_._type -eq 0 } | Sort-Object _lineIndex)
                    $blueNotes = @($group | Where-Object { $_._type -eq 1 } | Sort-Object _lineIndex)

                    $rResult = Process-Stack -notes $redNotes
                    $bResult = Process-Stack -notes $blueNotes

                    if ($rResult.DeletedCount -gt 0 -or $bResult.DeletedCount -gt 0) {
                        $bmName = "[SC:"
                        if ($rResult.DeletedCount -gt 0) { $bmName += " R$($rResult.DeletedCount)" }
                        if ($bResult.DeletedCount -gt 0) { 
                            if ($rResult.DeletedCount -gt 0) { $bmName += "B$($bResult.DeletedCount)" }
                            else { $bmName += " B$($bResult.DeletedCount)" }
                        }
                        $bmName += "]"
                        
                        $bm = New-Object PSObject -Property @{
                            _time = [double]$tKey
                            _name = $bmName
                            _color = @(1, 1, 1)
                        }
                        [void]$bookmarksToAdd.Add($bm)
                        foreach ($deletedNote in $rResult.DeletedNotes) { [void]$changedNotes.Add($deletedNote) }
                        foreach ($deletedNote in $bResult.DeletedNotes) { [void]$changedNotes.Add($deletedNote) }
                        $hasChanges = $true
                    }

                    $survivors = @()
                    if ($null -ne $rResult.Survivor) { $survivors += $rResult.Survivor }
                    if ($null -ne $bResult.Survivor) { $survivors += $bResult.Survivor }

                    foreach ($note in $survivors) {
                        $noteChanged = $false

                        if ($note._lineLayer -gt 0) {
                            $note._lineLayer = 0
                            $noteChanged = $true
                        }

                        if ($note._time -le $cutoffBeat -and $note._cutDirection -in 4,5,6,7) {
                            if ($note._cutDirection -in 4,5) { $note._cutDirection = 0 }
                            else { $note._cutDirection = 1 }
                            $noteChanged = $true
                        }

                        if ($note._type -eq 0) {
                            $isLaneChanged = ($lastRedLane -ne -1 -and $lastRedLane -ne $note._lineIndex)
                            if ($note._cutDirection -in 2,3) {
                                if ($lastRedDir -in 0,4,5) { $note._cutDirection = 1 } else { $note._cutDirection = 0 }
                                $noteChanged = $true
                            } elseif ($isLaneChanged) {
                                if ($lastRedDir -in 0,4,5 -and $note._cutDirection -in 0,4,5) {
                                    $note._cutDirection = 1
                                    $noteChanged = $true
                                } elseif ($lastRedDir -in 1,6,7 -and $note._cutDirection -in 1,6,7) {
                                    $note._cutDirection = 0
                                    $noteChanged = $true
                                }
                            }
                            $lastRedDir = $note._cutDirection
                            $lastRedLane = $note._lineIndex
                        } elseif ($note._type -eq 1) {
                            $isLaneChanged = ($lastBlueLane -ne -1 -and $lastBlueLane -ne $note._lineIndex)
                            if ($note._cutDirection -in 2,3) {
                                if ($lastBlueDir -in 0,4,5) { $note._cutDirection = 1 } else { $note._cutDirection = 0 }
                                $noteChanged = $true
                            } elseif ($isLaneChanged) {
                                if ($lastBlueDir -in 0,4,5 -and $note._cutDirection -in 0,4,5) {
                                    $note._cutDirection = 1
                                    $noteChanged = $true
                                } elseif ($lastBlueDir -in 1,6,7 -and $note._cutDirection -in 1,6,7) {
                                    $note._cutDirection = 0
                                    $noteChanged = $true
                                }
                            }
                            $lastBlueDir = $note._cutDirection
                            $lastBlueLane = $note._lineIndex
                        }

                        if ($noteChanged) {
                            [void]$changedNotes.Add($note)
                            $hasChanges = $true
                        }
                        [void]$finalNotes.Add($note)
                    }
                }

                $mapData._notes = $finalNotes.ToArray()

                if ($bookmarksToAdd.Count -gt 0) {
                    if ($null -eq $mapData._customData) {
                        Add-Member -InputObject $mapData -MemberType NoteProperty -Name "_customData" -Value (New-Object PSObject) -Force
                    }
                    if ($null -eq $mapData._customData._bookmarks) {
                        Add-Member -InputObject $mapData._customData -MemberType NoteProperty -Name "_bookmarks" -Value @() -Force
                    }
                    $existingBMs = [System.Collections.ArrayList]@($mapData._customData._bookmarks)
                    foreach ($bm in $bookmarksToAdd) { [void]$existingBMs.Add($bm) }
                    $mapData._customData._bookmarks = $existingBMs.ToArray()
                }
            }

            $changeCount = $changedNotes.Count
            if ($hasChanges) {
                $syncedFilesCount++
                $finalJson = ConvertTo-Json -InputObject $mapData -Depth 100 -Compress
                $finalJson = $finalJson -replace '(?<!\d)\.(\d)', '0.$1'
                $finalJson = Restore-Unicode $finalJson
                
                Save-MapJson $mapPath $finalJson
                
                Write-Host "  >> ${file}: Integrated Update Applied!" -ForegroundColor Yellow
                Write-Host "     [Result] Modified Notes: ${changeCount}" -ForegroundColor Cyan
            } else {
                Write-Host "  >> ${file}: Checked, but no changes needed." -ForegroundColor Gray
            }
        }
        if ($infoChanged) {
            $infoOut = ConvertTo-Json -InputObject $infoJson -Depth 100 -Compress
            $infoOut = $infoOut -replace '(?<!\d)\.(\d)', '0.$1'
            $infoOut = Restore-Unicode $infoOut
            Save-MapJson $infoPath $infoOut
            Write-Host "  >> Info.dat: Environment / NJS を更新しました。" -ForegroundColor Cyan
        }
        Write-Host " ${syncedFilesCount} files updated in ${folderName}" -ForegroundColor Green
        Write-Host ""
        
    } catch {
        throw "Error in ${folderName}: $($_.Exception.Message)"
    }
    return $true
}

if (Test-Path -LiteralPath $target -PathType Container) {
    if (-not (Process-Replace -Folder $target)) {
        $found = $false
        Get-ChildItem -LiteralPath $target -Directory | Where-Object { -not ($_.Attributes -band [IO.FileAttributes]::ReparsePoint) } | ForEach-Object { if (Process-Replace -Folder $_.FullName) { $found = $true } }
        if (-not $found) { throw "Info.dat が見つかりません: $target" }
    }
}