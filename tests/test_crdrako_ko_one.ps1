# ============================================================================
# 测试脚本: test_crdrako_ko_one.ps1
# 目标: 验证 CRDRAKO KO-ONE (373E:006A 有线 / 373E:006B 2.4G 8K) 64B Feature 新协议
#       帧构建、回包解析、通用引擎 PID 隔离、BuiltInDrivers 能力契约、沙盒保护与
#       Automatic Profile 多游戏热切换签名逻辑。
# ============================================================================
$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "..\tools\TestHarness.ps1")

$asm = Load-FerrisPulseAssembly
$root = Get-FerrisPulseRoot
$BF = [System.Reflection.BindingFlags]"Public,NonPublic,Instance,Static"

$tHelper = $asm.GetType("RazerBatteryTray.CrdrakoDeviceHelper", $true)
$tUniv = $asm.GetType("RazerBatteryTray.UniversalGamingDeviceHelper", $true)
$tBuiltIn = $asm.GetType("RazerBatteryTray.BuiltInDrivers", $true)
$tReg = $asm.GetType("RazerBatteryTray.HardwareDriverRegistry", $true)
$tDm = $asm.GetType("RazerBatteryTray.DeviceManager", $true)
$tInfo = $asm.GetType("RazerBatteryTray.MouseBatteryInfo", $true)
$tCat = $asm.GetType("RazerBatteryTray.DeviceCategory", $true)
$tMain = $asm.GetType("RazerBatteryTray.MainForm", $true)
$tProfile = $asm.GetType("RazerBatteryTray.GameProfile", $true)
$tDesc = $asm.GetType("RazerBatteryTray.HidDeviceDescriptor", $true)

Invoke-TestCase "1. CrdrakoDeviceHelper.cs UTF-8 BOM 与 C# 5.0 规范检查" {
    $srcPath = Join-Path $root "src\Hardware\CrdrakoDeviceHelper.cs"
    Assert-True (Test-Path $srcPath) "CrdrakoDeviceHelper.cs exists"
    $rawBytes = [System.IO.File]::ReadAllBytes($srcPath)
    Assert-True ($rawBytes.Length -ge 3 -and $rawBytes[0] -eq 0xEF -and $rawBytes[1] -eq 0xBB -and $rawBytes[2] -eq 0xBF) "UTF-8 BOM present"
    $src = [System.IO.File]::ReadAllText($srcPath, [System.Text.Encoding]::UTF8)
    Assert-True ($src.Contains("AI MAINTENANCE DIRECTIVE")) "AI maintenance header present"
    $codeOnly = (($src -split "`r?`n") | Where-Object { $_ -notmatch '^\s*//' }) -join "`n"
    Assert-True (-not $codeOnly.Contains('$"' )) "No C# 6 string interpolation"
    Assert-True (-not $codeOnly.Contains("nameof(")) "No C# 6 nameof"
}

Invoke-TestCase "2. 64B Feature 帧构建：有线(devId=0x00) vs 无线(devId=0x02) 与 125~8000Hz 编码" {
    $fwWired = [byte[]]$tHelper.GetMethod("BuildGetFirmwareVersionPayload").Invoke($null, @($true))
    $fwWireless = [byte[]]$tHelper.GetMethod("BuildGetFirmwareVersionPayload").Invoke($null, @($false))
    Assert-Equal 64 $fwWired.Length "Payload length 64"
    Assert-Equal 0x00 $fwWired[2] "Wired devId = 0x00"
    Assert-Equal 0x02 $fwWireless[2] "Wireless devId = 0x02"
    Assert-Equal 0x10 $fwWireless[3] "FW len = 0x10"
    Assert-Equal 0x81 $fwWireless[5] "FW cmd = 0x81"

    $batTx = [byte[]]$tHelper.GetMethod("BuildGetBatteryPayload").Invoke($null, @($false))
    Assert-Equal 0x02 $batTx[2] "Battery wireless devId"
    Assert-Equal 0x02 $batTx[3] "Battery len"
    Assert-Equal 0x83 $batTx[5] "Battery cmd 0x83"

    $pairedTx = [byte[]]$tHelper.GetMethod("BuildGetDonglePairedPidPayload").Invoke($null, @())
    Assert-Equal 0x01 $pairedTx[2] "Dongle query devId = 0x01"
    Assert-Equal 0x8B $pairedTx[5] "Paired PID cmd = 0x8B"
    Assert-Equal 0x02 $pairedTx[6] "Paired PID arg = 0x02"

    # Official St()/Mt() polling rate table (IsNewProtocol = 1)
    $rateMap = @{
        125  = 0x08
        250  = 0x04
        500  = 0x02
        1000 = 0x01
        2000 = 0x20
        4000 = 0x40
        8000 = 0x80
    }
    foreach ($hz in $rateMap.Keys) {
        $expectedCode = [byte]$rateMap[$hz]
        $enc = [byte]$tHelper.GetMethod("EncodePollingRate").Invoke($null, @([int]$hz))
        Assert-Equal $expectedCode $enc ("EncodePollingRate(" + $hz + ")")
        $dec = [int]$tHelper.GetMethod("DecodePollingRate").Invoke($null, @([byte]$expectedCode))
        Assert-Equal $hz $dec ("DecodePollingRate(0x" + $expectedCode.ToString("X2") + ")")

        $txRate = [byte[]]$tHelper.GetMethod("BuildSetPollingRatePayload").Invoke($null, @($false, [byte]1, [int]$hz))
        Assert-Equal 0x02 $txRate[2] "Rate TX wireless devId"
        Assert-Equal 0x01 $txRate[4] "Rate TX group = 1"
        Assert-Equal 0x00 $txRate[5] "Rate TX set cmd = 0"
        Assert-Equal 0x01 $txRate[6] "Rate TX profileId = 1"
        Assert-Equal $expectedCode $txRate[7] ("Rate TX value for " + $hz)
    }
    # Official firmware quirk: 0x10 normalizes to 1000Hz
    Assert-Equal 1000 ([int]$tHelper.GetMethod("DecodePollingRate").Invoke($null, @([byte]0x10))) "Decode 0x10 quirk -> 1000Hz"
    Assert-Equal $null ($tHelper.GetMethod("BuildSetPollingRatePayload").Invoke($null, @($false, [byte]1, 3000))) "Reject unsupported 3000Hz"

    # Multi-stage XY DPI payload (big-endian uint16)
    $txStages = [byte[]]$tHelper.GetMethod("BuildSetDpiStagesPayload").Invoke($null, @($false, [byte]2, [int[]]@(800, 1600), [int[]]@(800, 1200)))
    Assert-Equal 0x1A $txStages[3] "SetDpiStages len = 26"
    Assert-Equal 0x01 $txStages[4] "SetDpiStages group = 1"
    Assert-Equal 0x01 $txStages[5] "SetDpiStages cmd = 1"
    Assert-Equal 0x02 $txStages[6] "SetDpiStages profileId = 2"
    Assert-Equal 0x02 $txStages[7] "SetDpiStages count = 2"
    Assert-Equal 0x03 $txStages[8] "Stage1 X hi (800 = 0x0320)"
    Assert-Equal 0x20 $txStages[9] "Stage1 X lo"
    Assert-Equal 0x06 $txStages[12] "Stage2 X hi (1600 = 0x0640)"
    Assert-Equal 0x40 $txStages[13] "Stage2 X lo"
    Assert-Equal 0x04 $txStages[14] "Stage2 Y hi (1200 = 0x04B0)"
    Assert-Equal 0xB0 $txStages[15] "Stage2 Y lo"

    $txAct = [byte[]]$tHelper.GetMethod("BuildSetActiveDpiStagePayload").Invoke($null, @($true, [byte]1, 2))
    Assert-Equal 0x00 $txAct[2] "SetActiveDPI wired devId = 0"
    Assert-Equal 0x02 $txAct[5] "SetActiveDPI cmd = 2"
    Assert-Equal 0x02 $txAct[7] "SetActiveDPI stage = 2"

    # Competitive Mode (FixedFPS >=20000FPS, cmd 0x93 / 0x13)
    $txCompGet = [byte[]]$tHelper.GetMethod("BuildGetCompetitiveModePayload").Invoke($null, @($false, [byte]1))
    Assert-Equal 0x02 $txCompGet[2] "GetCompetitiveMode wireless devId = 0x02"
    Assert-Equal 0x02 $txCompGet[3] "GetCompetitiveMode len = 0x02"
    Assert-Equal 0x01 $txCompGet[4] "GetCompetitiveMode group = 0x01"
    Assert-Equal 0x93 $txCompGet[5] "GetCompetitiveMode cmd = 0x93"
    Assert-Equal 0x01 $txCompGet[6] "GetCompetitiveMode profileId = 1"

    $txCompOn = [byte[]]$tHelper.GetMethod("BuildSetCompetitiveModePayload").Invoke($null, @($true, [byte]2, $true))
    Assert-Equal 0x00 $txCompOn[2] "SetCompetitiveMode wired devId = 0x00"
    Assert-Equal 0x01 $txCompOn[4] "SetCompetitiveMode group = 0x01"
    Assert-Equal 0x13 $txCompOn[5] "SetCompetitiveMode cmd = 0x13"
    Assert-Equal 0x02 $txCompOn[6] "SetCompetitiveMode profileId = 2"
    Assert-Equal 0x01 $txCompOn[7] "SetCompetitiveMode enabled = 1"

    $txCompOff = [byte[]]$tHelper.GetMethod("BuildSetCompetitiveModePayload").Invoke($null, @($false, [byte]1, $false))
    Assert-Equal 0x00 $txCompOff[7] "SetCompetitiveMode disabled = 0"

    # LOD (Lift-Off Distance: 0.7mm=0x87, 1mm=0x01, 2mm=0x02, cmd 0x88 / 0x08)
    $lodMap = @{
        7  = 0x87
        10 = 0x01
        20 = 0x02
    }
    foreach ($tenths in $lodMap.Keys) {
        $expectedCode = [byte]$lodMap[$tenths]
        $encLod = [byte]$tHelper.GetMethod("EncodeLod").Invoke($null, @([int]$tenths))
        Assert-Equal $expectedCode $encLod ("EncodeLod(" + $tenths + ")")
        $decLod = [int]$tHelper.GetMethod("DecodeLod").Invoke($null, @([byte]$expectedCode))
        Assert-Equal $tenths $decLod ("DecodeLod(0x" + $expectedCode.ToString("X2") + ")")

        $txLodSet = [byte[]]$tHelper.GetMethod("BuildSetLodPayload").Invoke($null, @($false, [byte]1, [int]$tenths))
        Assert-Equal 0x02 $txLodSet[2] "SetLOD wireless devId = 0x02"
        Assert-Equal 0x01 $txLodSet[4] "SetLOD group = 0x01"
        Assert-Equal 0x08 $txLodSet[5] "SetLOD cmd = 0x08"
        Assert-Equal 0x01 $txLodSet[6] "SetLOD profileId = 1"
        Assert-Equal $expectedCode $txLodSet[7] ("SetLOD code for " + $tenths)
    }
    $txLodGet = [byte[]]$tHelper.GetMethod("BuildGetLodPayload").Invoke($null, @($true, [byte]2))
    Assert-Equal 0x00 $txLodGet[2] "GetLOD wired devId = 0x00"
    Assert-Equal 0x01 $txLodGet[4] "GetLOD group = 0x01"
    Assert-Equal 0x88 $txLodGet[5] "GetLOD cmd = 0x88"
    Assert-Equal 0x02 $txLodGet[6] "GetLOD profileId = 2"
    Assert-Equal $null ($tHelper.GetMethod("BuildSetLodPayload").Invoke($null, @($false, [byte]1, 15))) "Reject unsupported LOD 1.5mm"

    # Hyper Mode (stock firmware independent switch: Group=0x01, GET=0x8B, SET=0x0B)
    $txHyperGet = [byte[]]$tHelper.GetMethod("BuildGetHyperModePayload").Invoke($null, @($false, [byte]1))
    Assert-Equal 0x02 $txHyperGet[2] "GetHyperMode wireless devId = 0x02"
    Assert-Equal 0x02 $txHyperGet[3] "GetHyperMode len = 0x02"
    Assert-Equal 0x01 $txHyperGet[4] "GetHyperMode group = 0x01"
    Assert-Equal 0x8B $txHyperGet[5] "GetHyperMode cmd = 0x8B"
    Assert-Equal 0x01 $txHyperGet[6] "GetHyperMode profileId = 1"

    $txHyperOn = [byte[]]$tHelper.GetMethod("BuildSetHyperModePayload").Invoke($null, @($true, [byte]2, $true))
    Assert-Equal 0x00 $txHyperOn[2] "SetHyperMode wired devId = 0x00"
    Assert-Equal 0x01 $txHyperOn[4] "SetHyperMode group = 0x01"
    Assert-Equal 0x0B $txHyperOn[5] "SetHyperMode cmd = 0x0B"
    Assert-Equal 0x02 $txHyperOn[6] "SetHyperMode profileId = 2"
    Assert-Equal 0x01 $txHyperOn[7] "SetHyperMode enabled = 1"

    $txHyperOff = [byte[]]$tHelper.GetMethod("BuildSetHyperModePayload").Invoke($null, @($false, [byte]1, $false))
    Assert-Equal 0x00 $txHyperOff[7] "SetHyperMode disabled = 0"

    # Speed Click (stock firmware dual-slot: Group=0x00, GET=0x9A, SET=0x1A, p[7]=Slot1, p[8]=Slot2)
    $txScGet = [byte[]]$tHelper.GetMethod("BuildGetSpeedClickPayload").Invoke($null, @($false, [byte]1))
    Assert-Equal 0x02 $txScGet[2] "GetSpeedClick wireless devId = 0x02"
    Assert-Equal 0x03 $txScGet[3] "GetSpeedClick len = 0x03"
    Assert-Equal 0x00 $txScGet[4] "GetSpeedClick group = 0x00"
    Assert-Equal 0x9A $txScGet[5] "GetSpeedClick cmd = 0x9A"
    Assert-Equal 0x01 $txScGet[6] "GetSpeedClick profileId = 1"

    $txScSet = [byte[]]$tHelper.GetMethod("BuildSetSpeedClickPayload").Invoke($null, @($true, [byte]3, $true, $false))
    Assert-Equal 0x00 $txScSet[2] "SetSpeedClick wired devId = 0x00"
    Assert-Equal 0x03 $txScSet[3] "SetSpeedClick len = 0x03"
    Assert-Equal 0x00 $txScSet[4] "SetSpeedClick group = 0x00"
    Assert-Equal 0x1A $txScSet[5] "SetSpeedClick cmd = 0x1A"
    Assert-Equal 0x03 $txScSet[6] "SetSpeedClick profileId = 3"
    Assert-Equal 0x01 $txScSet[7] "SetSpeedClick slot1 = 1"
    Assert-Equal 0x00 $txScSet[8] "SetSpeedClick slot2 = 0"
}

Invoke-TestCase "3. 回包回放解析：65B/64B 电量、充电、休眠拒零、固件版本、配对 PID、回报率与 XY DPI" {
    # 65B battery response (leading 0x00 Report ID): 83% discharging
    $rxBat65 = New-Object byte[] 65
    $rxBat65[0] = 0x00; $rxBat65[1] = 0xA1; $rxBat65[3] = 0x02; $rxBat65[4] = 0x02; $rxBat65[6] = 0x83; $rxBat65[7] = 0x00; $rxBat65[8] = 83
    $bArgs = @([byte[]]$rxBat65, [int]0, [bool]$false)
    $okBat = [bool]$tHelper.GetMethod("TryParseBatteryResponse").Invoke($null, $bArgs)
    Assert-True $okBat "65B battery parsed"
    Assert-Equal 83 $bArgs[1] "Battery 83%"
    Assert-True (-not $bArgs[2]) "Discharging false"

    # 64B battery response (without Report ID): 72% charging
    $rxBat64 = New-Object byte[] 64
    $rxBat64[0] = 0xA1; $rxBat64[2] = 0x00; $rxBat64[3] = 0x02; $rxBat64[5] = 0x83; $rxBat64[6] = 0x01; $rxBat64[7] = 72
    $bArgs2 = @([byte[]]$rxBat64, [int]0, [bool]$false)
    $okBat2 = [bool]$tHelper.GetMethod("TryParseBatteryResponse").Invoke($null, $bArgs2)
    Assert-True $okBat2 "64B battery parsed"
    Assert-Equal 72 $bArgs2[1] "Battery 72%"
    Assert-True $bArgs2[2] "Charging true"

    # 0% sleeping frame must be rejected
    $rxBatZero = New-Object byte[] 65
    $rxBatZero[0] = 0x00; $rxBatZero[1] = 0xA1; $rxBatZero[4] = 0x02; $rxBatZero[6] = 0x83; $rxBatZero[7] = 0x00; $rxBatZero[8] = 0
    $bArgs3 = @([byte[]]$rxBatZero, [int]0, [bool]$false)
    Assert-True (-not [bool]$tHelper.GetMethod("TryParseBatteryResponse").Invoke($null, $bArgs3)) "Reject 0% sleeping battery"

    # Firmware version online vs sleeping
    $rxFw = New-Object byte[] 65
    $rxFw[0] = 0x00; $rxFw[1] = 0xA1; $rxFw[6] = 0x81; $rxFw[7] = 1; $rxFw[8] = 9; $rxFw[9] = 2; $rxFw[10] = 5
    $fwArgs = @([byte[]]$rxFw, [string]"", [bool]$false)
    Assert-True ([bool]$tHelper.GetMethod("TryParseFirmwareVersionResponse").Invoke($null, $fwArgs)) "FW parsed"
    Assert-Equal "1.9.2.5" $fwArgs[1] "FW string 1.9.2.5"
    Assert-True $fwArgs[2] "FW online"

    $rxFwZero = New-Object byte[] 65
    $rxFwZero[0] = 0x00; $rxFwZero[1] = 0xA1; $rxFwZero[6] = 0x81
    $fwArgs0 = @([byte[]]$rxFwZero, [string]"", [bool]$false)
    Assert-True ([bool]$tHelper.GetMethod("TryParseFirmwareVersionResponse").Invoke($null, $fwArgs0)) "Zero FW parsed"
    Assert-True (-not $fwArgs0[2]) "Zero FW treated as sleeping/offline"

    # Dongle paired PID = 0x006A
    $rxPid = New-Object byte[] 65
    $rxPid[0] = 0x00; $rxPid[1] = 0xA1; $rxPid[6] = 0x8B; $rxPid[11] = 0x00; $rxPid[12] = 0x6A
    $pidArgs = @([byte[]]$rxPid, [int]0)
    Assert-True ([bool]$tHelper.GetMethod("TryParseDonglePairedPidResponse").Invoke($null, $pidArgs)) "Paired PID parsed"
    Assert-Equal 0x006A $pidArgs[1] "Paired PID = 0x006A"

    # Polling rate 4000Hz (0x40) and 0x10 quirk -> 1000Hz
    $rxRate = New-Object byte[] 65
    $rxRate[0] = 0x00; $rxRate[1] = 0xA1; $rxRate[6] = 0x80; $rxRate[7] = 0x01; $rxRate[8] = 0x40
    $rArgs = @([byte[]]$rxRate, [int]0)
    Assert-True ([bool]$tHelper.GetMethod("TryParsePollingRateResponse").Invoke($null, $rArgs)) "4000Hz parsed"
    Assert-Equal 4000 $rArgs[1] "PollingRate = 4000"

    $rxRate10 = New-Object byte[] 65
    $rxRate10[0] = 0x00; $rxRate10[1] = 0xA1; $rxRate10[6] = 0x80; $rxRate10[7] = 0x01; $rxRate10[8] = 0x10
    $rArgs10 = @([byte[]]$rxRate10, [int]0)
    Assert-True ([bool]$tHelper.GetMethod("TryParsePollingRateResponse").Invoke($null, $rArgs10)) "0x10 quirk parsed"
    Assert-Equal 1000 $rArgs10[1] "0x10 -> 1000Hz"

    # DPI stages table (2 stages: 800x800, 1200x900)
    $rxDpi = New-Object byte[] 65
    $rxDpi[0] = 0x00; $rxDpi[1] = 0xA1; $rxDpi[5] = 0x01; $rxDpi[6] = 0x81; $rxDpi[7] = 0x01; $rxDpi[8] = 0x02
    $rxDpi[9] = 0x03; $rxDpi[10] = 0x20; $rxDpi[11] = 0x03; $rxDpi[12] = 0x20
    $rxDpi[13] = 0x04; $rxDpi[14] = 0xB0; $rxDpi[15] = 0x03; $rxDpi[16] = 0x84
    $dArgs = @([byte[]]$rxDpi, [int[]]@(), [int[]]@())
    Assert-True ([bool]$tHelper.GetMethod("TryParseDpiStagesResponse").Invoke($null, $dArgs)) "DPI stages parsed"
    Assert-Equal 2 $dArgs[1].Length "Stage count = 2"
    Assert-Equal 800 $dArgs[1][0] "Stage1 X = 800"
    Assert-Equal 1200 $dArgs[1][1] "Stage2 X = 1200"
    Assert-Equal 900 $dArgs[2][1] "Stage2 Y = 900"

    # Competitive mode 65B ON & 64B OFF responses
    $rxCompOn = New-Object byte[] 65
    $rxCompOn[0] = 0x00; $rxCompOn[1] = 0xA1; $rxCompOn[5] = 0x01; $rxCompOn[6] = 0x93; $rxCompOn[7] = 0x01; $rxCompOn[8] = 0x01
    $cArgsOn = @([byte[]]$rxCompOn, [bool]$false)
    Assert-True ([bool]$tHelper.GetMethod("TryParseCompetitiveModeResponse").Invoke($null, $cArgsOn)) "65B competitive ON parsed"
    Assert-True ([bool]$cArgsOn[1]) "Competitive mode ON = true"

    $rxCompOff = New-Object byte[] 64
    $rxCompOff[0] = 0xA1; $rxCompOff[4] = 0x01; $rxCompOff[5] = 0x93; $rxCompOff[6] = 0x01; $rxCompOff[7] = 0x00
    $cArgsOff = @([byte[]]$rxCompOff, [bool]$true)
    Assert-True ([bool]$tHelper.GetMethod("TryParseCompetitiveModeResponse").Invoke($null, $cArgsOff)) "64B competitive OFF parsed"
    Assert-True (-not [bool]$cArgsOff[1]) "Competitive mode OFF = false"

    # LOD 65B (0.7mm = 0x87) & 64B (2mm = 0x02) responses
    $rxLod65 = New-Object byte[] 65
    $rxLod65[0] = 0x00; $rxLod65[1] = 0xA1; $rxLod65[5] = 0x01; $rxLod65[6] = 0x88; $rxLod65[7] = 0x01; $rxLod65[8] = 0x87
    $lArgs65 = @([byte[]]$rxLod65, [int]0)
    Assert-True ([bool]$tHelper.GetMethod("TryParseLodResponse").Invoke($null, $lArgs65)) "65B LOD 0.7mm parsed"
    Assert-Equal 7 ([int]$lArgs65[1]) "LOD 0x87 -> 7 (0.7mm)"

    $rxLod64 = New-Object byte[] 64
    $rxLod64[0] = 0xA1; $rxLod64[4] = 0x01; $rxLod64[5] = 0x88; $rxLod64[6] = 0x01; $rxLod64[7] = 0x02
    $lArgs64 = @([byte[]]$rxLod64, [int]0)
    Assert-True ([bool]$tHelper.GetMethod("TryParseLodResponse").Invoke($null, $lArgs64)) "64B LOD 2mm parsed"
    Assert-Equal 20 ([int]$lArgs64[1]) "LOD 0x02 -> 20 (2mm)"

    # Hyper Mode 65B ON, 64B OFF, and Group=0x00 PairedPid(0x8B) collision rejection
    $rxHyperOn = New-Object byte[] 65
    $rxHyperOn[0] = 0x00; $rxHyperOn[1] = 0xA1; $rxHyperOn[5] = 0x01; $rxHyperOn[6] = 0x8B; $rxHyperOn[7] = 0x01; $rxHyperOn[8] = 0x01
    $hArgsOn = @([byte[]]$rxHyperOn, [bool]$false)
    Assert-True ([bool]$tHelper.GetMethod("TryParseHyperModeResponse").Invoke($null, $hArgsOn)) "65B Hyper Mode ON parsed"
    Assert-True ([bool]$hArgsOn[1]) "Hyper Mode ON = true"

    $rxHyperOff = New-Object byte[] 64
    $rxHyperOff[0] = 0xA1; $rxHyperOff[4] = 0x01; $rxHyperOff[5] = 0x8B; $rxHyperOff[6] = 0x01; $rxHyperOff[7] = 0x00
    $hArgsOff = @([byte[]]$rxHyperOff, [bool]$true)
    Assert-True ([bool]$tHelper.GetMethod("TryParseHyperModeResponse").Invoke($null, $hArgsOff)) "64B Hyper Mode OFF parsed"
    Assert-True (-not [bool]$hArgsOff[1]) "Hyper Mode OFF = false"

    $rxPairedCollision = New-Object byte[] 65
    $rxPairedCollision[0] = 0x00; $rxPairedCollision[1] = 0xA1; $rxPairedCollision[5] = 0x00; $rxPairedCollision[6] = 0x8B; $rxPairedCollision[8] = 0x01
    $hArgsCol = @([byte[]]$rxPairedCollision, [bool]$false)
    Assert-True (-not [bool]$tHelper.GetMethod("TryParseHyperModeResponse").Invoke($null, $hArgsCol)) "Reject GroupSystem 0x8B paired PID frame in HyperMode parser"

    # Speed Click 65B (Slot1=ON, Slot2=OFF) & 64B (Slot1=OFF, Slot2=ON)
    $rxSc65 = New-Object byte[] 65
    $rxSc65[0] = 0x00; $rxSc65[1] = 0xA1; $rxSc65[5] = 0x00; $rxSc65[6] = 0x9A; $rxSc65[7] = 0x01; $rxSc65[8] = 0x01; $rxSc65[9] = 0x00
    $scArgs65 = @([byte[]]$rxSc65, [bool]$false, [bool]$false)
    Assert-True ([bool]$tHelper.GetMethod("TryParseSpeedClickResponse").Invoke($null, $scArgs65)) "65B Speed Click parsed"
    Assert-True ([bool]$scArgs65[1] -and -not [bool]$scArgs65[2]) "Speed Click Slot1=true, Slot2=false"

    $rxSc64 = New-Object byte[] 64
    $rxSc64[0] = 0xA1; $rxSc64[4] = 0x00; $rxSc64[5] = 0x9A; $rxSc64[6] = 0x01; $rxSc64[7] = 0x00; $rxSc64[8] = 0x01
    $scArgs64 = @([byte[]]$rxSc64, [bool]$true, [bool]$false)
    Assert-True ([bool]$tHelper.GetMethod("TryParseSpeedClickResponse").Invoke($null, $scArgs64)) "64B Speed Click parsed"
    Assert-True ((-not [bool]$scArgs64[1]) -and [bool]$scArgs64[2]) "Speed Click Slot1=false, Slot2=true"
}

Invoke-TestCase "4. 端点隔离、BuiltInDrivers 注册、Razer Viper V4 Pro 同级能力契约与沙盒保护" {
    # UniversalGamingDeviceHelper rejects KO-ONE (006A/006B) while keeping other 0x373E devices intact
    $mIsSup = $tUniv.GetMethod("IsSupportedGamingDevice")
    Assert-True (-not [bool]$mIsSup.Invoke($null, @([int]0x373E, [string]"\\?\hid#vid_373e&pid_006a&mi_01#7&1", [string]"CRDRAKO KO-ONE"))) "UniversalGaming excludes 373E:006A"
    Assert-True (-not [bool]$mIsSup.Invoke($null, @([int]0x373E, [string]"\\?\hid#vid_373e&pid_006b&mi_01#7&2", [string]"CRDRAKO KO-ONE 8K"))) "UniversalGaming excludes 373E:006B"
    Assert-True ([bool]$mIsSup.Invoke($null, @([int]0x373E, [string]"\\?\hid#vid_373e&pid_0015&mi_01#7&3", [string]"LAMZU 4K"))) "UniversalGaming keeps other 373E devices"

    # Control endpoint filter rejects pure mouse motion endpoint & accepts 65B vendor feature endpoint
    $dMotion = [Activator]::CreateInstance($tDesc)
    $dMotion.VendorId = 0x373E; $dMotion.ProductId = 0x006B; $dMotion.UsagePage = 0x0001; $dMotion.Usage = 0x0002; $dMotion.FeatureReportLength = 65
    Assert-True (-not [bool]$tHelper.GetMethod("IsControlEndpoint").Invoke($null, @($dMotion))) "Reject mouse motion collection"

    $dCtrl = [Activator]::CreateInstance($tDesc)
    $dCtrl.VendorId = 0x373E; $dCtrl.ProductId = 0x006B; $dCtrl.UsagePage = 0xFF00; $dCtrl.Usage = 0x0001; $dCtrl.FeatureReportLength = 65
    Assert-True ([bool]$tHelper.GetMethod("IsControlEndpoint").Invoke($null, @($dCtrl))) "Accept 65B vendor feature collection"

    # Driver registration & full capabilities parity
    $tBuiltIn.GetMethod("EnsureRegistered").Invoke($null, @()) | Out-Null
    $dev = [Activator]::CreateInstance($tInfo)
    $dev.DeviceId = "CRDRAKO:373E:006B"
    $dev.HardwareFingerprint = "HID:373E:006B"
    $dev.Brand = "CRDRAKO"
    $dev.DeviceName = "CRDRAKO KO-ONE"
    $dev.Category = [Enum]::Parse($tCat, "Mouse")

    $drv = $tReg.GetMethod("ResolveDriver").Invoke($null, @($dev))
    Assert-True ($null -ne $drv -and $drv.DriverId -eq "BuiltIn:CrdrakoMouse") "ResolveDriver -> BuiltIn:CrdrakoMouse"
    Assert-True ($drv.MatchesVidPid(0x373E, 0x006A) -and $drv.MatchesVidPid(0x373E, 0x006B)) "Matches both wired 006A and wireless 006B"

    $tReg.GetMethod("EnsureCapabilitiesInitialized").Invoke($null, @($dev)) | Out-Null
    Assert-True $dev.Capabilities.SupportsBattery "SupportsBattery"
    Assert-True $dev.Capabilities.SupportsDpi "SupportsDpi"
    Assert-True $dev.Capabilities.SupportsDpiStages "SupportsDpiStages"
    Assert-True $dev.Capabilities.SupportsXyIndependence "SupportsXyIndependence"
    Assert-True $dev.Capabilities.SupportsPollingRate "SupportsPollingRate"
    Assert-True $dev.Capabilities.SupportsCompetitiveMode "SupportsCompetitiveMode"
    Assert-True $dev.Capabilities.SupportsHyperMode "SupportsHyperMode"
    Assert-True $dev.Capabilities.SupportsSpeedClick "SupportsSpeedClick"
    Assert-True $dev.Capabilities.SupportsLod "SupportsLod"
    Assert-Equal 3 $dev.Capabilities.SupportedLodTenthsMm.Length "3 LOD levels (0.7/1/2mm)"
    Assert-True $dev.Capabilities.SupportsHardwareDpiMonitor "SupportsHardwareDpiMonitor"
    Assert-Equal 50 $dev.Capabilities.MinDpi "MinDpi = 50"
    Assert-Equal 30000 $dev.Capabilities.MaxDpi "MaxDpi = 30000"
    Assert-Equal 50 $dev.Capabilities.DpiStep "DpiStep = 50"
    Assert-Equal 7 $dev.Capabilities.SupportedPollingRates.Length "7 polling rates (125..8000)"

    # DeviceId variants include HID & Gaming legacy IDs for deduplication
    $vars = $tDm.GetMethod("GetDeviceIdVariants").Invoke($null, @("CRDRAKO:373E:006B"))
    Assert-True ($vars.Contains("HID:373E:006B") -and $vars.Contains("Gaming:373E:006B")) "DeviceId variants deduplicate legacy IDs"

    # Hardware write sandbox guard
    Assert-True (-not [bool]$tHelper.GetMethod("SetPollingRate").Invoke($null, @(4000))) "Sandbox blocks SetPollingRate"
    Assert-True (-not [bool]$tHelper.GetMethod("SetDpiStage").Invoke($null, @(2))) "Sandbox blocks SetDpiStage"
    Assert-True (-not [bool]$tHelper.GetMethod("SetDpiValue").Invoke($null, @(1600, 1600, 1))) "Sandbox blocks SetDpiValue"
    Assert-True (-not [bool]$tHelper.GetMethod("UpdateHardwareStages").Invoke($null, @(1, [int[]]@(800, 1200), [int[]]@(800, 1200)))) "Sandbox blocks UpdateHardwareStages"
    Assert-True (-not [bool]$tHelper.GetMethod("SetCompetitiveMode").Invoke($null, @($true))) "Sandbox blocks SetCompetitiveMode"
    Assert-True (-not [bool]$tHelper.GetMethod("SetHyperMode").Invoke($null, @($true))) "Sandbox blocks SetHyperMode"
    Assert-True (-not [bool]$tHelper.GetMethod("SetSpeedClick").Invoke($null, @($true, $false))) "Sandbox blocks SetSpeedClick"
    Assert-True (-not [bool]$tHelper.GetMethod("SetLod").Invoke($null, @(7))) "Sandbox blocks SetLod"
}

Invoke-TestCase "5. MainForm 竞技模式与 LOD UI/联动、GameProfile 序列化与多游戏热切换键验证" {
    $form = New-SandboxMainForm $false
    try {
        $null = $form.Handle
        $form.Visible = $true
        $dev = [Activator]::CreateInstance($tInfo)
        $dev.DeviceId = "CRDRAKO:373E:006B"
        $dev.Brand = "CRDRAKO"
        $dev.DeviceName = "CRDRAKO KO-ONE"
        $dev.Category = [Enum]::Parse($tCat, "Mouse")
        $dev.IsConnected = $true
        $dev.PollingRate = 4000
        $dev.SupportedPollingRates = [int[]]@(125, 250, 500, 1000, 2000, 4000, 8000)
        $dev.DpiStages = [int[]]@(800, 1600)
        $dev.Dpi = 800
        $dev.DpiStage = 1
        $dev.CompetitiveMode = $true
        $dev.HyperMode = $true
        $dev.SpeedClickSlot1 = $true
        $dev.SpeedClickSlot2 = $false
        $dev.LodTenthsMm = 7
        $dev.SupportedLodTenthsMm = [int[]]@(7, 10, 20)

        $mSupp = $tMain.GetMethod("IsDeviceSupportingAutoGameRate", $BF)
        $mComp = $tMain.GetMethod("IsDeviceSupportingCompetitiveMode", $BF)
        $mHyper = $tMain.GetMethod("IsDeviceSupportingHyperMode", $BF)
        $mSpeed = $tMain.GetMethod("IsDeviceSupportingSpeedClick", $BF)
        $mLod = $tMain.GetMethod("IsDeviceSupportingLod", $BF)
        Assert-True ([bool]$mSupp.Invoke($form, @($dev))) "MainForm supports AutoGameRate/DPI for CRDRAKO KO-ONE"
        Assert-True ([bool]$mComp.Invoke($form, @($dev))) "MainForm supports CompetitiveMode for CRDRAKO KO-ONE"
        Assert-True ([bool]$mHyper.Invoke($form, @($dev))) "MainForm supports HyperMode for CRDRAKO KO-ONE"
        Assert-True ([bool]$mSpeed.Invoke($form, @($dev))) "MainForm supports SpeedClick for CRDRAKO KO-ONE"
        Assert-True ([bool]$mLod.Invoke($form, @($dev))) "MainForm supports LOD for CRDRAKO KO-ONE"

        # Performance & GameOpt card height checks
        $mBaseH2 = $tMain.GetMethod("GetPerformanceCardBaseHeight", $BF, $null, [Type[]]@([bool], [bool]), $null)
        $mBaseH3 = $tMain.GetMethod("GetPerformanceCardBaseHeight", $BF, $null, [Type[]]@([bool], [bool], [bool]), $null)
        Assert-Equal 148 ([int]$mBaseH2.Invoke($null, @($false, $false))) "Standard mouse collapsed height 148"
        Assert-Equal 255 ([int]$mBaseH2.Invoke($null, @($false, $true))) "Standard mouse expanded height 255"
        Assert-Equal 185 ([int]$mBaseH2.Invoke($null, @($true, $false))) "Competitive-only mouse collapsed height 185"
        Assert-Equal 329 ([int]$mBaseH2.Invoke($null, @($true, $true))) "Competitive-only mouse expanded height 329"
        Assert-Equal 222 ([int]$mBaseH3.Invoke($null, @($true, $true, $false))) "Comp+LOD mouse collapsed height 222"
        Assert-Equal 403 ([int]$mBaseH3.Invoke($null, @($true, $true, $true))) "Comp+LOD mouse expanded height 403"

        $tMain.GetMethod("SelectDeviceSubTab", $BF).Invoke($form, @([int]1)) | Out-Null
        $tMain.GetMethod("UpdatePerformanceSection", $BF).Invoke($form, @($dev, $dev.BrandColor)) | Out-Null
        $lblBadge = $tMain.GetField("lblLiveRateBadge", $BF).GetValue($form)
        Assert-True ($lblBadge.Visible -and $lblBadge.Text.Contains("Hyper")) "Live badge displays Hyper Mode status: $($lblBadge.Text)"
        $btnCompOn = $tMain.GetField("btnCompModeOn", $BF).GetValue($form)
        Assert-True ($btnCompOn.Visible -and $btnCompOn.Selected) "btnCompModeOn visible and selected when hardware ON"
        $chkHyper = $tMain.GetField("chkHyperMode", $BF).GetValue($form)
        Assert-True ($chkHyper.Visible -and $chkHyper.Checked) "chkHyperMode visible and checked when hardware ON"
        $chkSc1 = $tMain.GetField("chkSpeedClickSlot1", $BF).GetValue($form)
        $chkSc2 = $tMain.GetField("chkSpeedClickSlot2", $BF).GetValue($form)
        Assert-True ($chkSc1.Visible -and $chkSc1.Checked -and $chkSc2.Visible -and (-not $chkSc2.Checked)) "Speed Click dual switches reflect Slot1=ON, Slot2=OFF"
        $btnLods = $tMain.GetField("btnLodOptions", $BF).GetValue($form)
        Assert-True ($btnLods[0].Visible -and $btnLods[0].Selected -and $btnLods[0].Text -eq "0.7mm") "btnLodOptions[0] visible and selected for 0.7mm"

        # Turning on AutoGameOpt on Tab 1 enables Competitive Mode, Hyper Mode, Speed Click, and LOD with minimalist labels
        $mSelTab = $tMain.GetMethod("SelectMainTab", $BF)
        $mSelTab.Invoke($form, @([int]1)) | Out-Null
        $tMain.GetMethod("SetAutoGameOptEnabled", $BF).Invoke($form, @($true)) | Out-Null
        Assert-True ([bool]$tMain.GetField("autoGameCompModeEnabled", $BF).GetValue($form)) "AutoGameOpt enables autoGameCompModeEnabled on KO-ONE"
        Assert-True ([bool]$tMain.GetField("autoGameHyperModeEnabled", $BF).GetValue($form)) "AutoGameOpt enables autoGameHyperModeEnabled on KO-ONE"
        Assert-True ([bool]$tMain.GetField("autoGameSpeedClickEnabled", $BF).GetValue($form)) "AutoGameOpt enables autoGameSpeedClickEnabled on KO-ONE"
        Assert-True ([bool]$tMain.GetField("autoGameLodEnabled", $BF).GetValue($form)) "AutoGameOpt enables autoGameLodEnabled on KO-ONE"
        $chkGameComp = $tMain.GetField("chkAutoGameCompMode", $BF).GetValue($form)
        Assert-True ($chkGameComp.Visible -and $chkGameComp.Checked -and $chkGameComp.Text -eq "竞技模式") "chkAutoGameCompMode visible & checked on Tab 1"
        $chkGameHyper = $tMain.GetField("chkAutoGameHyperMode", $BF).GetValue($form)
        Assert-True ($chkGameHyper.Visible -and $chkGameHyper.Checked -and $chkGameHyper.Text -eq "Hyper Mode") "chkAutoGameHyperMode visible & checked on Tab 1"
        $chkGameSpeed = $tMain.GetField("chkAutoGameSpeedClick", $BF).GetValue($form)
        Assert-True ($chkGameSpeed.Visible -and $chkGameSpeed.Checked -and $chkGameSpeed.Text -eq "Speed Click") "chkAutoGameSpeedClick visible & checked on Tab 1"
        $chkGameLod = $tMain.GetField("chkAutoGameLod", $BF).GetValue($form)
        Assert-True ($chkGameLod.Visible -and $chkGameLod.Checked -and $chkGameLod.Text -eq "LOD") "chkAutoGameLod visible & checked on Tab 1"
        Assert-Equal "DPI" ($tMain.GetField("chkAutoGameDpi", $BF).GetValue($form).Text) "De-esports DPI label"
        Assert-Equal "回报率" ($tMain.GetField("chkAutoGameRate", $BF).GetValue($form).Text) "De-esports polling rate label"
        Assert-Equal "进入游戏自动应用以下配置，退出后恢复默认" ($tMain.GetField("lblGameOptSub", $BF).GetValue($form).Text) "Minimalist GameOpt card subtitle"
        Assert-Equal "进入全屏游戏自动切换配置，切回桌面自动恢复默认档位" ($tMain.GetField("lblPageSub", $BF).GetValue($form).Text) "Minimalist Games page subtitle"
        $mHwH4 = $tMain.GetMethod("GetHardwarePerfCardBaseHeight", $BF, $null, [Type[]]@([bool], [bool], [bool], [bool]), $null)
        $mGoH5 = $tMain.GetMethod("GetGameOptCardBaseHeight", $BF, $null, [Type[]]@([bool], [bool], [bool], [bool], [bool]), $null)
        Assert-Equal 312 ([int]$mHwH4.Invoke($null, @($true, $true, $true, $true))) "Hardware perf card height for Comp+LOD+Hyper+SpeedClick = 312"
        Assert-Equal 394 ([int]$mGoH5.Invoke($null, @($true, $true, $true, $true, $true))) "GameOpt card height for Comp+Hyper+SpeedClick+LOD expanded = 394"

        # OpenMouse Mono / OLED / Light 3-theme switching + collapsible sidebar on Tab 2
        $mSelTab.Invoke($form, @([int]2)) | Out-Null
        $tTheme = $asm.GetType("RazerBatteryTray.UiTheme", $true)
        $tThemeKind = $asm.GetType("RazerBatteryTray.UiThemeKind", $true)
        $origTheme = $tTheme.GetProperty("CurrentTheme", $BF).GetValue($null, $null)
        try {
            $mSetTheme = $tMain.GetMethod("SetUiTheme", $BF)

            $mSetTheme.Invoke($form, @([Enum]::Parse($tThemeKind, "Light"))) | Out-Null
            Assert-True ([bool]$tTheme.GetProperty("IsLightMode", $BF).GetValue($null, $null)) "UiTheme switches to OpenMouse Light"
            Assert-Equal ([System.Drawing.Color]::FromArgb(242, 242, 239).ToArgb()) $form.BackColor.ToArgb() "Light Bg #F2F2EF"

            $mSetTheme.Invoke($form, @([Enum]::Parse($tThemeKind, "Oled"))) | Out-Null
            Assert-True ([bool]$tTheme.GetProperty("IsOledMode", $BF).GetValue($null, $null)) "UiTheme switches to OpenMouse OLED"
            Assert-Equal ([System.Drawing.Color]::FromArgb(0, 0, 0).ToArgb()) $form.BackColor.ToArgb() "OLED Bg #000000"

            $mSetTheme.Invoke($form, @([Enum]::Parse($tThemeKind, "Mono"))) | Out-Null
            Assert-True ([bool]$tTheme.GetProperty("IsMonoMode", $BF).GetValue($null, $null)) "UiTheme switches to OpenMouse Mono"
            Assert-Equal ([System.Drawing.Color]::FromArgb(13, 13, 14).ToArgb()) $form.BackColor.ToArgb() "Mono Bg #0D0D0E"
        } finally {
            $tMain.GetMethod("SetUiTheme", $BF).Invoke($form, @($origTheme)) | Out-Null
        }
        $side = $tMain.GetField("openMouseSidebar", $BF).GetValue($form)
        $expW = $side.Width
        $tMain.GetMethod("ToggleSidebarCollapsed", $BF).Invoke($form, $null) | Out-Null
        Assert-True ($side.Collapsed -and $side.Width -lt $expW) "OpenMouse sidebar collapses smoothly"
        $tMain.GetMethod("ToggleSidebarCollapsed", $BF).Invoke($form, $null) | Out-Null
        Assert-True ((-not $side.Collapsed) -and $side.Width -eq $expW) "OpenMouse sidebar expands back"
        $mSelTab.Invoke($form, @([int]0)) | Out-Null

        # Custom theme color (#AEE9FF) syncs across performance, Hyper Mode, Speed Click, LOD, settings, and refresh controls
        $dev.CustomThemeColorHex = "#AEE9FF"
        $expectedColor = $dev.BrandColor.ToArgb()
        $tMain.GetMethod("ApplyAccentThemeColor", $BF).Invoke($form, @($dev.BrandColor)) | Out-Null
        Assert-Equal $expectedColor $tMain.GetField("btnGameHyperOn", $BF).GetValue($form).AccentColor.ToArgb() "btnGameHyperOn AccentColor synced"
        Assert-Equal $expectedColor $chkHyper.AccentColor.ToArgb() "chkHyperMode AccentColor synced"
        Assert-Equal $expectedColor $chkSc1.AccentColor.ToArgb() "chkSpeedClickSlot1 AccentColor synced"
        Assert-Equal $expectedColor $tMain.GetField("chkGameSpeedClickSlot1", $BF).GetValue($form).AccentColor.ToArgb() "chkGameSpeedClickSlot1 AccentColor synced"
        Assert-Equal $expectedColor $btnLods[0].AccentColor.ToArgb() "btnLodOptions[0] AccentColor synced"
        Assert-Equal $expectedColor $tMain.GetField("btnGameLodOptions", $BF).GetValue($form)[0].AccentColor.ToArgb() "btnGameLodOptions[0] AccentColor synced"
        Assert-Equal $expectedColor $chkGameLod.AccentColor.ToArgb() "chkAutoGameLod AccentColor synced"
        Assert-Equal $expectedColor $tMain.GetField("btnGameRates", $BF).GetValue($form)[0].AccentColor.ToArgb() "btnGameRates AccentColor synced"
        Assert-Equal $expectedColor $chkGameHyper.AccentColor.ToArgb() "chkAutoGameHyperMode AccentColor synced"
        Assert-Equal $expectedColor $chkGameSpeed.AccentColor.ToArgb() "chkAutoGameSpeedClick AccentColor synced"
        Assert-Equal $expectedColor $tMain.GetField("btnStyleCapsule", $BF).GetValue($form).AccentColor.ToArgb() "btnStyleCapsule AccentColor synced"
        Assert-Equal $expectedColor $tMain.GetField("btnRefresh", $BF).GetValue($form).NormalColor.ToArgb() "btnRefresh NormalColor synced"
    } finally { $form.Dispose() }

    # GameProfile legacy comp= compatibility + Hyper Mode / Speed Click / LOD serialization roundtrip
    $pComp = [Activator]::CreateInstance($tProfile, @("valorant.exe", 2, 4000, "", "Valorant"))
    $pComp.CustomCompetitiveMode = 1
    $pComp.CustomHyperMode = 1
    $pComp.CustomSpeedClickSlot1 = 1
    $pComp.CustomSpeedClickSlot2 = -1
    $pComp.CustomLodTenthsMm = 7
    $cfgStr = [string]$tProfile.GetMethod("ToConfigString").Invoke($pComp, $null)
    Assert-True ($cfgStr.Contains("comp=1") -and $cfgStr.Contains("hyper=1") -and $cfgStr.Contains("sc1=1") -and $cfgStr.Contains("sc2=-1") -and $cfgStr.Contains("lod=7")) "GameProfile serializes legacy comp=1 + hyper=1 + sc1=1 + sc2=-1 + lod=7"
    $parsedComp = $tProfile.GetMethod("Parse").Invoke($null, @($cfgStr))
    Assert-Equal 1 ([int]$parsedComp.CustomCompetitiveMode) "GameProfile parses legacy comp=1"
    Assert-Equal 1 ([int]$parsedComp.CustomHyperMode) "GameProfile parses hyper=1"
    Assert-Equal 1 ([int]$parsedComp.CustomSpeedClickSlot1) "GameProfile parses sc1=1"
    Assert-Equal -1 ([int]$parsedComp.CustomSpeedClickSlot2) "GameProfile parses sc2=-1"
    Assert-Equal 7 ([int]$parsedComp.CustomLodTenthsMm) "GameProfile parses lod=7"

    $pCompOnly = [Activator]::CreateInstance($tProfile, @("apex.exe", 0, 0, "", "Apex"))
    $pCompOnly.CustomHyperMode = -1
    Assert-True ([bool]$pCompOnly.IsCustomConfigured) "CustomHyperMode=-1 counts as IsCustomConfigured"

    $pLodOnly = [Activator]::CreateInstance($tProfile, @("pubg.exe", 0, 0, "", "PUBG"))
    $pLodOnly.CustomLodTenthsMm = 20
    Assert-True ([bool]$pLodOnly.IsCustomConfigured) "CustomLodTenthsMm=20 counts as IsCustomConfigured"

    $mKey = $tMain.GetMethod("BuildGameProfileSwitchKey", $BF)
    Assert-Equal "" ([string]$mKey.Invoke($null, @($null))) "Null profile key is empty"
    $pDef = [Activator]::CreateInstance($tProfile, @("overwatch.exe", 0, 0, "", "守望先锋"))
    Assert-Equal "" ([string]$mKey.Invoke($null, @($pDef))) "Unconfigured profile key is empty"
    $pOw = [Activator]::CreateInstance($tProfile, @("overwatch.exe", 1, 4000, "", "守望先锋"))
    $pOw.CustomCompetitiveMode = 1
    $pOw.CustomHyperMode = 1
    $pOw.CustomSpeedClickSlot1 = 1
    $pOw.CustomSpeedClickSlot2 = -1
    $pOw.CustomLodTenthsMm = 7
    $pCs = [Activator]::CreateInstance($tProfile, @("cs2.exe", 2, 8000, "", "CS2"))
    $kOw = [string]$mKey.Invoke($null, @($pOw))
    $kCs = [string]$mKey.Invoke($null, @($pCs))
    Assert-Equal "overwatch.exe|1|4000|1|1|1|-1|7" $kOw "Overwatch profile switch key with comp=1, hyper=1, sc1=1, sc2=-1 & lod=7"
    Assert-Equal "cs2.exe|2|8000|0|0|0|0|0" $kCs "CS2 profile switch key"
    Assert-True ($kOw -ne $kCs) "Distinct games yield distinct profile switch keys"
}

Invoke-TestCase "6. WebHID 共存守护：FILE_SHARE_RW、短连接单事务释放、500ms 温和轮询与托盘暂停开关" {
    # 1) HidTransport.cs every CreateFile invocation must use FILE_SHARE_READ | FILE_SHARE_WRITE
    $hidSrc = [IO.File]::ReadAllText((Join-Path $root "src\Hardware\HidTransport.cs"), [System.Text.Encoding]::UTF8)
    $cfMatches = [regex]::Matches($hidSrc, 'CreateFile\s*\(([^;]{1,300})\)')
    $callCount = 0
    foreach ($m in $cfMatches) {
        if ($m.Value -match 'string\s+FileName') { continue }
        $callCount++
        Assert-True ($m.Value -match 'FILE_SHARE_READ\s*\|\s*FILE_SHARE_WRITE') ("HidTransport CreateFile must share RW: " + $m.Value)
    }
    Assert-True ($callCount -ge 5) "Verified all HidTransport CreateFile calls ($callCount)"

    # 2) CrdrakoDeviceHelper opens handles strictly inside TryExecuteOnEndpoint (short-lived per transaction)
    $crSrc = [IO.File]::ReadAllText((Join-Path $root "src\Hardware\CrdrakoDeviceHelper.cs"), [System.Text.Encoding]::UTF8)
    $openCalls = [regex]::Matches($crSrc, '\bOpenFeatureChannel\s*\(').Count
    Assert-Equal 2 $openCalls "OpenFeatureChannel defined once and called only inside TryExecuteOnEndpoint"

    # 3) CRDRAKO adaptive DPI poll interval uses 500ms gentle cadence (never 50ms mailbox hammering)
    $mCalc = $tMain.GetMethod("CalculateAdaptiveDpiPollInterval", $BF, $null, [Type[]]@([double], [bool], [string], [bool], [long]), $null)
    Assert-Equal 500 ([int]$mCalc.Invoke($null, @([double]5.0, [bool]$false, "CRDRAKO", [bool]$false, [long]0))) "CRDRAKO active poll 500ms"
    Assert-Equal 500 ([int]$mCalc.Invoke($null, @([double]5.0, [bool]$false, "CRDRAKO", [bool]$true, [long]0))) "CRDRAKO gaming poll 500ms"
    Assert-Equal 1000 ([int]$mCalc.Invoke($null, @([double]60.0, [bool]$false, "CRDRAKO", [bool]$false, [long]0))) "CRDRAKO idle poll 1000ms"

    # 4) Global communication pause toggle + Tray menu item state + zero-IO guard
    $tBus = $asm.GetType("RazerBatteryTray.HardwareCommandBus", $true)
    $pPaused = $tBus.GetProperty("IsCommunicationPaused", $BF)
    $form = New-SandboxMainForm $false
    try {
        $miPause = $tMain.GetField("pauseCommMenuItem", $BF).GetValue($form)
        Assert-True ($null -ne $miPause -and $miPause.Text.Contains("暂停设备通信")) "Tray pauseCommMenuItem initialized"

        $tMain.GetMethod("SetCommunicationPaused", $BF).Invoke($form, @($true, $false)) | Out-Null
        Assert-True ([bool]$pPaused.GetValue($null, $null)) "HardwareCommandBus.IsCommunicationPaused = true"
        Assert-True ($miPause.Checked -and $miPause.Text.Contains("恢复设备通信")) "Tray menu switches to resume text & checked"
        Assert-True ($null -eq $tHelper.GetMethod("QueryDevice").Invoke($null, @())) "Paused QueryDevice returns null without HID IO"

        $dqArgs = @([int]0, [int]0, [int]0, [int]0)
        Assert-True (-not [bool]$tHelper.GetMethod("FastQueryDpi").Invoke($null, $dqArgs)) "Paused FastQueryDpi returns false without HID IO"

        $tMain.GetMethod("SetCommunicationPaused", $BF).Invoke($form, @($false, $false)) | Out-Null
        Assert-True (-not [bool]$pPaused.GetValue($null, $null)) "HardwareCommandBus.IsCommunicationPaused restored to false"
        Assert-True ((-not $miPause.Checked) -and $miPause.Text.Contains("暂停设备通信")) "Tray menu restored to pause text"
    } finally {
        $pPaused.SetValue($null, $false, $null)
        $form.Dispose()
    }
}

Invoke-TestCase "7. 专属游戏策略弹窗：真实板载 DPI 档位、20K 竞技模式、Hyper Mode、Speed Click 与摘要展示" {
    $tGps = $asm.GetType("RazerBatteryTray.GameProfileSettingForm", $true)
    $tGpm = $asm.GetType("RazerBatteryTray.GameProcessManagerForm", $true)
    $tGp = $asm.GetType("RazerBatteryTray.GameProfile", $true)
    $tUiTheme = $asm.GetType("RazerBatteryTray.UiTheme", $true)
    $tUiKind = $asm.GetType("RazerBatteryTray.UiThemeKind", $true)

    $prof = [Activator]::CreateInstance($tGp)
    $prof.ProcessName = "osu!.exe"
    $prof.CustomDpiStage = 1
    $prof.CustomPollingRate = 2000
    $prof.CustomCompetitiveMode = 1
    $prof.CustomHyperMode = 1
    $prof.CustomSpeedClickSlot1 = 1
    $prof.CustomSpeedClickSlot2 = -1
    $prof.CustomLodTenthsMm = 7

    $mSummary = $tGpm.GetMethod("BuildProfileSummary", $BF)
    $list = New-Object System.Collections.Generic.List[string]
    [void]$list.Add("osu!.exe")
    $dictType = [System.Collections.Generic.Dictionary``2].MakeGenericType([string], $tGp)
    $dict = [Activator]::CreateInstance($dictType)
    $dict.Add("osu!.exe", $prof)
    $gpmCbType = [Action``4].MakeGenericType([System.Collections.Generic.List[string]], [bool], [int], $dictType)
    $gpmCtor = $tGpm.GetConstructor([Type[]]@(
        [float], [System.Collections.Generic.List[string]], [bool], [int],
        $dictType, [int[]], [int[]], $gpmCbType
    ))
    $gpm = $gpmCtor.Invoke([object[]]@(
        [float]1.0, ([System.Collections.Generic.List[string]]$list), $true, 1,
        $dict.PSObject.BaseObject, [int[]]@(800), [int[]]@(125, 250, 500, 1000, 2000, 4000, 8000), $null
    ))
    try {
        $summary = [string]$mSummary.Invoke($gpm, @($prof))
        Assert-True ($summary.Contains("800DPI")) "Summary contains real 800DPI value"
        Assert-True ($summary.Contains("2000Hz")) "Summary contains polling rate"
        Assert-True ($summary.Contains("20K开")) "Summary contains 20K competitive mode"
        Assert-True ($summary.Contains("Hyper开")) "Summary contains Hyper Mode"
        Assert-True ($summary.Contains("SC 左开/右关")) "Summary contains Speed Click Slot 1/2"
        Assert-True ($summary.Contains("0.7mm")) "Summary contains LOD"
    } finally {
        $gpm.Dispose()
    }

    $savedRef = New-Object System.Collections.ArrayList
    $cbType = [Action``1].MakeGenericType($tGp)
    $onSave = { param($p) [void]$savedRef.Add($p) }.GetNewClosure()
    $ctor = $tGps.GetConstructor([Type[]]@(
        [float], [string], [string], [System.Drawing.Image], $tGp,
        [int[]], [int[]], [bool], [bool], [bool], [int[]], $cbType
    ))
    Assert-True ($null -ne $ctor) "12-parameter GameProfileSettingForm constructor exists"

    $dlg = $ctor.Invoke(@(
        [float]1.0, "osu!.exe", "osu!", $null, $prof,
        [int[]]@(800), [int[]]@(125, 250, 500, 1000, 2000, 4000, 8000),
        $true, $true, $true, [int[]]@(7, 10, 20), $null
    ))
    try {
        $stageBtns = $tGps.GetField("stageButtons", $BF).GetValue($dlg)
        $rateBtns = $tGps.GetField("rateButtons", $BF).GetValue($dlg)
        $compBtns = $tGps.GetField("compButtons", $BF).GetValue($dlg)
        $hyperBtns = $tGps.GetField("hyperButtons", $BF).GetValue($dlg)
        $sc1Btns = $tGps.GetField("sc1Buttons", $BF).GetValue($dlg)
        $sc2Btns = $tGps.GetField("sc2Buttons", $BF).GetValue($dlg)
        $lodBtns = $tGps.GetField("lodButtons", $BF).GetValue($dlg)

        Assert-Equal 2 $stageBtns.Count "1 real DPI stage (800) yields exactly 2 buttons (默认 + 800), no fake stages"
        Assert-Equal 8 $rateBtns.Count "7 rates + 默认 = 8 rate buttons"
        Assert-Equal 3 $compBtns.Count "20K Competitive Mode has 3 buttons (跟随默认/关闭/开启)"
        Assert-Equal 3 $hyperBtns.Count "Hyper Mode has 3 buttons (跟随默认/关闭/开启)"
        Assert-Equal 3 $sc1Btns.Count "Speed Click Slot 1 has 3 buttons"
        Assert-Equal 3 $sc2Btns.Count "Speed Click Slot 2 has 3 buttons"
        Assert-Equal 4 $lodBtns.Count "LOD has 4 buttons (跟随默认/0.7mm/1mm/2mm)"
    } finally {
        $dlg.Dispose()
    }
}

Invoke-TestCase "8. 托盘双击防崩溃守护：SafeBeginInvoke 重建排队、64位 LParam 防溢出与单档 OSD 防除零" {
    # 1) SafeBeginInvoke queues safely during handle recreation without throwing
    $form = New-SandboxMainForm $false
    try {
        $fRecreating = $tMain.GetField("isRecreatingHandle", $BF)
        $mSafeInvoke = $tMain.GetMethod("SafeBeginInvoke", $BF)
        $mFlush = $tMain.GetMethod("FlushPendingUiActions", $BF)
        $fPending = $tMain.GetField("pendingUiActions", $BF)

        $fRecreating.SetValue($form, $true)
        $ran = $false
        $act = [Action]{ $script:ran = $true }
        $mSafeInvoke.Invoke($form, @($act)) | Out-Null
        $q = $fPending.GetValue($form)
        Assert-Equal 1 $q.Count "SafeBeginInvoke queued action during RecreateHandle instead of throwing"
        $fRecreating.SetValue($form, $false)
        $mFlush.Invoke($form, @()) | Out-Null
        Assert-Equal 0 $q.Count "FlushPendingUiActions drained deferred queue after handle recreation"
    } finally {
        $form.Dispose()
    }

    # 2) MultiTrayIconHost handles 64-bit LParam with upper bits set without OverflowException
    $tHost = $asm.GetType("RazerBatteryTray.MultiTrayIconHost", $true)
    $hostInst = [Activator]::CreateInstance($tHost)
    try {
        $mOnMsg = $tHost.GetMethod("OnWindowMessage", $BF)
        $msg = New-Object System.Windows.Forms.Message
        $msg.Msg = 0x8100 # CallbackMsgBase + 0
        if ([IntPtr]::Size -eq 8) {
            $msg.LParam = [IntPtr]::new([long]0x00007FFF00000203)
        } else {
            $msg.LParam = [IntPtr]::new([int]0x00000203)
        }
        $args = @([System.Windows.Forms.Message]$msg)
        $handled = [bool]$mOnMsg.Invoke($hostInst, $args)
        Assert-True $handled "64-bit high-bit LParam WM_LBUTTONDBLCLK handled without OverflowException"
    } finally {
        $hostInst.Dispose()
    }

    # 3) DpiOsdForm with 1 DPI stage renders all 3 styles without division-by-zero NaN crash
    $tOsd = $asm.GetType("RazerBatteryTray.DpiOsdForm", $true)
    $osd = [Activator]::CreateInstance($tOsd, @([float]1.0))
    try {
        foreach ($st in @(0, 1, 2)) {
            $osd.OsdStyle = $st
            $osd.ShowDpi(800, 800, 1, 1, "CRDRAKO")
            $bmp = New-Object System.Drawing.Bitmap($osd.Width, $osd.Height)
            try {
                $osd.DrawToBitmap($bmp, (New-Object System.Drawing.Rectangle(0, 0, $osd.Width, $osd.Height)))
            } finally {
                $bmp.Dispose()
            }
        }
        Assert-True $true "1-stage DpiOsdForm rendered Style 0/1/2 without NaN/GDI+ crash"
    } finally {
        $osd.Dispose()
    }
}

Invoke-TestCase "9. 新增 4 项传感器与微动调校 (Motion Sync / Ripple / Angle Snap / Debounce) 协议帧、Group 隔离、GameProfile 与双语切换" {
    # 1) Payload builders (64B Feature Payload; Report ID 0x00 is prepended in transport)
    $pGetMs = $tHelper.GetMethod("BuildGetMotionSyncPayload").Invoke($null, @($false, [byte]1))
    Assert-Equal 64 $pGetMs.Length "GetMotionSync = 64B"
    Assert-Equal 0x02 $pGetMs[2] "Wireless devId = 0x02"
    Assert-Equal 0x01 $pGetMs[4] "MotionSync Group = 0x01 (Performance)"
    Assert-Equal 0x89 $pGetMs[5] "GetMotionSync Cmd = 0x89"
    Assert-Equal 0x01 $pGetMs[6] "GetMotionSync Profile = 1"

    $pSetMs = $tHelper.GetMethod("BuildSetMotionSyncPayload").Invoke($null, @($false, [byte]1, $true))
    Assert-Equal 0x01 $pSetMs[4] "SetMotionSync Group = 0x01"
    Assert-Equal 0x09 $pSetMs[5] "SetMotionSync Cmd = 0x09"
    Assert-Equal 0x01 $pSetMs[7] "SetMotionSync ON = 0x01"

    $pGetRp = $tHelper.GetMethod("BuildGetRippleControlPayload").Invoke($null, @($false, [byte]1))
    Assert-Equal 0x01 $pGetRp[4] "Ripple Group = 0x01"
    Assert-Equal 0x8A $pGetRp[5] "GetRipple Cmd = 0x8A"

    $pSetRp = $tHelper.GetMethod("BuildSetRippleControlPayload").Invoke($null, @($false, [byte]1, $true))
    Assert-Equal 0x0A $pSetRp[5] "SetRipple Cmd = 0x0A"
    Assert-Equal 0x01 $pSetRp[7] "SetRipple ON = 0x01"

    $pGetAs = $tHelper.GetMethod("BuildGetAngleSnapPayload").Invoke($null, @($false, [byte]1))
    Assert-Equal 0x01 $pGetAs[4] "AngleSnap Group = 0x01"
    Assert-Equal 0x84 $pGetAs[5] "GetAngleSnap Cmd = 0x84"

    $pSetAs = $tHelper.GetMethod("BuildSetAngleSnapPayload").Invoke($null, @($false, [byte]1, $true))
    Assert-Equal 0x04 $pSetAs[5] "SetAngleSnap Cmd = 0x04"
    Assert-Equal 0x01 $pSetAs[7] "SetAngleSnap ON = 0x01"

    $pGetDb = $tHelper.GetMethod("BuildGetDebounceTimePayload").Invoke($null, @($false, [byte]1))
    Assert-Equal 0x00 $pGetDb[4] "Debounce Group = 0x00 (System)"
    Assert-Equal 0x88 $pGetDb[5] "GetDebounce Cmd = 0x88"

    $pSetDb = $tHelper.GetMethod("BuildSetDebounceTimePayload").Invoke($null, @($true, [byte]1, 4))
    Assert-Equal 0x00 $pSetDb[2] "Wired devId = 0x00"
    Assert-Equal 0x00 $pSetDb[4] "SetDebounce Group = 0x00 (System)"
    Assert-Equal 0x08 $pSetDb[5] "SetDebounce Cmd = 0x08"
    Assert-Equal 0x04 $pSetDb[7] "SetDebounce 4ms = 0x04"

    # 2) Parsers (65B & 64B) + STRICT Group 0x00 vs Group 0x01 collision rejection on 0x88!
    $rxDb65 = New-Object byte[] 65
    $rxDb65[0] = 0x00; $rxDb65[1] = 0xA1; $rxDb65[5] = 0x00; $rxDb65[6] = 0x88; $rxDb65[7] = 0x01; $rxDb65[8] = 0x02
    $dbArgs = @([byte[]]$rxDb65, [int]-1)
    Assert-True ([bool]$tHelper.GetMethod("TryParseDebounceTimeResponse").Invoke($null, $dbArgs)) "65B Group 0x00 0x88 parsed as Debounce"
    Assert-Equal 2 ([int]$dbArgs[1]) "Debounce = 2ms"
    $lodColArgs = @([byte[]]$rxDb65, [int]0)
    Assert-True (-not [bool]$tHelper.GetMethod("TryParseLodResponse").Invoke($null, $lodColArgs)) "LOD parser rejects Group 0x00 0x88 Debounce frame!"

    $rxLod65 = New-Object byte[] 65
    $rxLod65[0] = 0x00; $rxLod65[1] = 0xA1; $rxLod65[5] = 0x01; $rxLod65[6] = 0x88; $rxLod65[7] = 0x01; $rxLod65[8] = 0x02
    $dbColArgs = @([byte[]]$rxLod65, [int]-1)
    Assert-True (-not [bool]$tHelper.GetMethod("TryParseDebounceTimeResponse").Invoke($null, $dbColArgs)) "Debounce parser rejects Group 0x01 0x88 LOD frame!"

    $rxMs = New-Object byte[] 65
    $rxMs[0] = 0x00; $rxMs[1] = 0xA1; $rxMs[5] = 0x01; $rxMs[6] = 0x89; $rxMs[7] = 0x01; $rxMs[8] = 0x01
    $msArgs = @([byte[]]$rxMs, [bool]$false)
    Assert-True ([bool]$tHelper.GetMethod("TryParseMotionSyncResponse").Invoke($null, $msArgs)) "MotionSync ON parsed"
    Assert-True ([bool]$msArgs[1]) "MotionSync = true"

    $rxRp = New-Object byte[] 64
    $rxRp[0] = 0xA1; $rxRp[4] = 0x01; $rxRp[5] = 0x8A; $rxRp[6] = 0x01; $rxRp[7] = 0x01
    $rpArgs = @([byte[]]$rxRp, [bool]$false)
    Assert-True ([bool]$tHelper.GetMethod("TryParseRippleControlResponse").Invoke($null, $rpArgs)) "64B RippleControl ON parsed"
    Assert-True ([bool]$rpArgs[1]) "RippleControl = true"

    $rxAs = New-Object byte[] 64
    $rxAs[0] = 0xA1; $rxAs[4] = 0x01; $rxAs[5] = 0x84; $rxAs[6] = 0x01; $rxAs[7] = 0x01
    $asArgs = @([byte[]]$rxAs, [bool]$false)
    Assert-True ([bool]$tHelper.GetMethod("TryParseAngleSnapResponse").Invoke($null, $asArgs)) "64B AngleSnap ON parsed"
    Assert-True ([bool]$asArgs[1]) "AngleSnap = true"

    # 3) Capabilities & Sandbox write protection
    $tBuiltIn.GetMethod("EnsureRegistered").Invoke($null, @()) | Out-Null
    $dev = [Activator]::CreateInstance($tInfo)
    $dev.DeviceId = "CRDRAKO:373E:006B"; $dev.Brand = "CRDRAKO"; $dev.DeviceName = "CRDRAKO KO-ONE"; $dev.Category = [Enum]::Parse($tCat, "Mouse")
    $tReg.GetMethod("EnsureCapabilitiesInitialized").Invoke($null, @($dev)) | Out-Null
    Assert-True $dev.Capabilities.SupportsDebounceTime "Capabilities.SupportsDebounceTime"
    Assert-True $dev.Capabilities.SupportsMotionSync "Capabilities.SupportsMotionSync"
    Assert-True $dev.Capabilities.SupportsRippleControl "Capabilities.SupportsRippleControl"
    Assert-True $dev.Capabilities.SupportsAngleSnap "Capabilities.SupportsAngleSnap"
    Assert-Equal 5 $dev.Capabilities.SupportedDebounceTimesMs.Length "5 debounce presets (0/1/2/4/8ms)"
    Assert-True (-not [bool]$tHelper.GetMethod("SetDebounceTime").Invoke($null, @(2))) "Sandbox blocks SetDebounceTime"
    Assert-True (-not [bool]$tHelper.GetMethod("SetMotionSync").Invoke($null, @($true))) "Sandbox blocks SetMotionSync"
    Assert-True (-not [bool]$tHelper.GetMethod("SetRippleControl").Invoke($null, @($true))) "Sandbox blocks SetRippleControl"
    Assert-True (-not [bool]$tHelper.GetMethod("SetAngleSnap").Invoke($null, @($true))) "Sandbox blocks SetAngleSnap"

    # 4) GameProfile backward-compatible + new field serialization
    $tProf = $asm.GetType("RazerBatteryTray.GameProfile", $true)
    $legacy = $tProf.GetMethod("Parse").Invoke($null, @("osu!.exe:dpi=1,rate=2000,hyper=1,sc1=1,sc2=-1,lod=10"))
    Assert-Equal -1 $legacy.CustomDebounceTimeMs "Legacy GameProfile defaults CustomDebounceTimeMs = -1"
    Assert-Equal 0 $legacy.CustomMotionSync "Legacy GameProfile defaults CustomMotionSync = 0"
    Assert-Equal 0 $legacy.CustomRippleControl "Legacy GameProfile defaults CustomRippleControl = 0"
    Assert-Equal 0 $legacy.CustomAngleSnap "Legacy GameProfile defaults CustomAngleSnap = 0"

    $modern = [Activator]::CreateInstance($tProf, @("valorant.exe"))
    $modern.CustomDebounceTimeMs = 1; $modern.CustomMotionSync = 1; $modern.CustomRippleControl = -1; $modern.CustomAngleSnap = -1
    Assert-True $modern.IsCustomConfigured "New tuning fields mark profile as custom configured"
    $rt = $tProf.GetMethod("Parse").Invoke($null, @($modern.ToConfigString()))
    Assert-Equal 1 $rt.CustomDebounceTimeMs "Round-trip CustomDebounceTimeMs = 1"
    Assert-Equal 1 $rt.CustomMotionSync "Round-trip CustomMotionSync = 1"
    Assert-Equal -1 $rt.CustomRippleControl "Round-trip CustomRippleControl = -1"
    Assert-Equal -1 $rt.CustomAngleSnap "Round-trip CustomAngleSnap = -1"

    # 5) Localization ZH/EN switching & Hyper Mode / Speed Click / 4 new features key coverage
    $tLoc = $asm.GetType("RazerBatteryTray.Localization", $true)
    $tLang = $asm.GetType("RazerBatteryTray.AppLanguage", $true)
    $origLang = $tLoc.GetProperty("CurrentLanguage").GetValue($null, $null)
    try {
        $tLoc.GetMethod("SetLanguage").Invoke($null, @([Enum]::Parse($tLang, "EnUs"), $false)) | Out-Null
        Assert-Equal "Performance" ($tLoc.GetMethod("Get").Invoke($null, @("tab.performance"))) "EN tab.performance"
        Assert-Equal "Hyper Mode" ($tLoc.GetMethod("Get").Invoke($null, @("perf.hyper_title"))) "EN perf.hyper_title"
        Assert-Equal "Speed Click" ($tLoc.GetMethod("Get").Invoke($null, @("perf.sc_title"))) "EN perf.sc_title"
        Assert-Equal "Debounce Time" ($tLoc.GetMethod("Get").Invoke($null, @("perf.debounce_title"))) "EN perf.debounce_title"
        Assert-Equal "Motion Sync" ($tLoc.GetMethod("Get").Invoke($null, @("perf.motion_title"))) "EN perf.motion_title"
        Assert-Equal "Ripple Control" ($tLoc.GetMethod("Get").Invoke($null, @("perf.ripple_title"))) "EN perf.ripple_title"
        Assert-Equal "Angle Snap" ($tLoc.GetMethod("Get").Invoke($null, @("perf.angle_title"))) "EN perf.angle_title"

        $tLoc.GetMethod("SetLanguage").Invoke($null, @([Enum]::Parse($tLang, "ZhCn"), $false)) | Out-Null
        Assert-Equal "性能调节" ($tLoc.GetMethod("Get").Invoke($null, @("tab.performance"))) "ZH tab.performance"
    } finally {
        $tLoc.GetMethod("SetLanguage").Invoke($null, @($origLang, $false)) | Out-Null
    }
}

Invoke-TestCase "10. LOD 落盘与防覆写闭环：Group+Cmd 强隔离、非游戏态冷启/退出不覆写、英文标题与完整性能卡片高度守卫" {
    # 1) Group+Cmd echo isolation (G0:0x88 Debounce vs G1:0x88 LOD; G0:0x8B PairedPid vs G1:0x8B HyperMode; 0xA2 reject)
    $mMatch = $tHelper.GetMethod("MatchesExpectedGroupAndCmd")
    $rxG0Db = New-Object byte[] 65
    $rxG0Db[0] = 0x00; $rxG0Db[1] = 0xA1; $rxG0Db[5] = 0x00; $rxG0Db[6] = 0x88; $rxG0Db[7] = 0x01; $rxG0Db[8] = 0x04
    Assert-True ([bool]$mMatch.Invoke($null, @([byte[]]$rxG0Db, [byte]0x00, [byte]0x88))) "G0:0x88 matches (0x00, 0x88)"
    Assert-True (-not [bool]$mMatch.Invoke($null, @([byte[]]$rxG0Db, [byte]0x01, [byte]0x88))) "G0:0x88 rejected for LOD (0x01, 0x88)"

    $rxG1Lod = New-Object byte[] 64
    $rxG1Lod[0] = 0xA1; $rxG1Lod[4] = 0x01; $rxG1Lod[5] = 0x88; $rxG1Lod[6] = 0x01; $rxG1Lod[7] = 0x01
    Assert-True ([bool]$mMatch.Invoke($null, @([byte[]]$rxG1Lod, [byte]0x01, [byte]0x88))) "64B G1:0x88 matches (0x01, 0x88)"
    Assert-True (-not [bool]$mMatch.Invoke($null, @([byte[]]$rxG1Lod, [byte]0x00, [byte]0x88))) "64B G1:0x88 rejected for Debounce (0x00, 0x88)"

    $rxG0Pid = New-Object byte[] 64
    $rxG0Pid[0] = 0xA1; $rxG0Pid[4] = 0x00; $rxG0Pid[5] = 0x8B
    Assert-True (-not [bool]$mMatch.Invoke($null, @([byte[]]$rxG0Pid, [byte]0x01, [byte]0x8B))) "G0:0x8B rejected for HyperMode (0x01, 0x8B)"

    $rxRej = New-Object byte[] 64
    $rxRej[0] = 0xA2; $rxRej[4] = 0x01; $rxRej[5] = 0x08
    Assert-True (-not [bool]$mMatch.Invoke($null, @([byte[]]$rxRej, [byte]0x01, [byte]0x08))) "0xA2 firmware rejection frame is rejected"

    # 2) UpdatePerformanceSection: preserves full 8-capability card height, preserves English lblPerfTitle, syncs desktopLodTenthsMm even when autoGameLodEnabled=true
    $tLoc = $asm.GetType("RazerBatteryTray.Localization", $true)
    $tLang = $asm.GetType("RazerBatteryTray.AppLanguage", $true)
    $origLang = $tLoc.GetProperty("CurrentLanguage").GetValue($null, $null)
    $form = New-SandboxMainForm $true
    try {
        $dev = [Activator]::CreateInstance($tInfo)
        $dev.DeviceId = "CRDRAKO:373E:006B"
        $dev.Brand = "CRDRAKO"
        $dev.DeviceName = "CRDRAKO KO-ONE"
        $dev.Category = [Enum]::Parse($tCat, "Mouse")
        $dev.BatteryPercent = 90
        $dev.PollingRate = 2000
        $dev.Dpi = 1600; $dev.DpiY = 1600; $dev.DpiStage = 2
        $dev.DpiStages = [int[]]@(800, 1600, 2400, 3200)
        $dev.DpiStagesY = [int[]]@(800, 1600, 2400, 3200)
        $dev.DpiStageCount = 4
        $dev.LodTenthsMm = 10
        $dev.DebounceTimeMs = 2
        $dev.MotionSync = $true
        $dev.RippleControl = $true
        $dev.AngleSnap = $false
        $tReg.GetMethod("EnsureCapabilitiesInitialized").Invoke($null, @($dev)) | Out-Null

        $tMain.GetField("selectedDevice", $BF).SetValue($form, $dev)
        $tMain.GetField("lastInfo", $BF).SetValue($form, $dev)
        $tMain.GetField("isGamingActive", $BF).SetValue($form, $false)
        $tMain.GetField("autoGameLodEnabled", $BF).SetValue($form, $true)
        $tMain.GetField("desktopLodTenthsMm", $BF).SetValue($form, [int]7)
        $tMain.GetField("desktopDebounceTimeMs", $BF).SetValue($form, [int]4)
        $tMain.GetField("lastManualTuningWriteTicks", $BF).SetValue($form, [long]0)

        # Non-gaming PerformStartupDesktopCalibration adopts real hardware LOD (10=1mm) instead of keeping stale 7 (0.7mm)
        $tMain.GetMethod("PerformStartupDesktopCalibration", $BF).Invoke($form, @($dev)) | Out-Null
        Assert-Equal 10 ([int]$tMain.GetField("desktopLodTenthsMm", $BF).GetValue($form)) "Startup calibration adopts hardware LOD 1mm instead of overwriting"
        Assert-Equal 2 ([int]$tMain.GetField("desktopDebounceTimeMs", $BF).GetValue($form)) "Startup calibration adopts hardware Debounce 2ms"
        Assert-True ([bool]$tMain.GetField("desktopMotionSync", $BF).GetValue($form)) "Startup calibration adopts hardware MotionSync ON"
        Assert-True ([bool]$tMain.GetField("desktopRippleControl", $BF).GetValue($form)) "Startup calibration adopts hardware RippleControl ON"

        # Reset desktopLodTenthsMm to stale 7 while autoGameLodEnabled=true, verify UpdatePerformanceSection syncs it to 10
        $tMain.GetField("desktopLodTenthsMm", $BF).SetValue($form, [int]7)
        $tLoc.GetMethod("SetLanguage").Invoke($null, @([Enum]::Parse($tLang, "EnUs"), $false)) | Out-Null
        $tMain.GetMethod("UpdatePerformanceSection", $BF).Invoke($form, @($dev, $dev.BrandColor)) | Out-Null
        Assert-Equal 10 ([int]$tMain.GetField("desktopLodTenthsMm", $BF).GetValue($form)) "UpdatePerformanceSection syncs desktopLodTenthsMm even when autoGameLodEnabled=true"

        $lblPerfTitle = $tMain.GetField("lblPerfTitle", $BF).GetValue($form)
        Assert-Equal ($tLoc.GetMethod("Get").Invoke($null, @("perf.card_title"))) $lblPerfTitle.Text "UpdatePerformanceSection keeps English perf.card_title"

        $cardPerf = $tMain.GetField("cardPerformance", $BF).GetValue($form)
        $dpiScale = [float]$tMain.GetField("dpiScale", $BF).GetValue($form)
        $expectedFullH = [int]([int]$tMain.GetMethod("GetHardwarePerfCardBaseHeightForCurrentDevice", $BF).Invoke($form, $null) * $dpiScale)
        Assert-True ($cardPerf.Height -ge ($expectedFullH - 2)) ("UpdatePerformanceSection preserves full 8-capability cardPerformance height (" + $cardPerf.Height + " vs " + $expectedFullH + ")")

        # 3) Non-gaming RestoreDesktopSettingsSynchronous source guard: never uses (isGamingActive || curDev.LodTenthsMm != desktopLodTenthsMm)
        $hwSrc = [IO.File]::ReadAllText((Join-Path $root "src\UI\Forms\MainForm.Hardware.cs"), [System.Text.Encoding]::UTF8)
        Assert-True (-not $hwSrc.Contains("isGamingActive || (curDev.LodTenthsMm > 0 && curDev.LodTenthsMm != desktopLodTenthsMm)")) "RestoreDesktopSettingsSynchronous no longer overwrites LOD when non-gaming"
        Assert-True ($hwSrc.Contains("if (isGamingActive && IsDeviceSupportingLod(curDev) && autoGameLodEnabled && desktopLodTenthsMm > 0)")) "RestoreDesktopSettingsSynchronous strictly requires isGamingActive for LOD restore"
    } finally {
        $tLoc.GetMethod("SetLanguage").Invoke($null, @($origLang, $false)) | Out-Null
        $form.Dispose()
    }
}

Write-Host "`nALL CRDRAKO KO-ONE TESTS PASSED." -ForegroundColor Green
exit 0
