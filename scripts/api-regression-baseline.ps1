param(
    [string]$BaseUrl = "http://localhost:5003",
    [string]$ProjectRoot = "H:\WeatherPlanner",
    [string]$OutputDir = "H:\WeatherPlanner\docs\demos\artifacts\api_regression_baseline",
    [switch]$StartApiIfNeeded
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

function Write-Info {
    param([string]$Message)
    Write-Host "[INFO] $Message"
}

function Write-Step {
    param([string]$Message)
    Write-Host ""
    Write-Host "== $Message =="
}

function Save-Json {
    param(
        [Parameter(Mandatory = $true)] [string]$Path,
        [Parameter(Mandatory = $true)] $Value
    )

    $directory = Split-Path -Parent $Path
    if (-not [string]::IsNullOrWhiteSpace($directory)) {
        New-Item -ItemType Directory -Force -Path $directory | Out-Null
    }

    $json = $Value | ConvertTo-Json -Depth 100
    [System.IO.File]::WriteAllText($Path, $json, [System.Text.Encoding]::UTF8)
}

function Test-ApiHealthy {
    param([string]$HealthUrl)

    try {
        $response = Invoke-RestMethod -Uri $HealthUrl -Method Get -TimeoutSec 5
        return $response.status -eq "healthy"
    }
    catch {
        return $false
    }
}

function Wait-ApiHealthy {
    param(
        [string]$HealthUrl,
        [int]$TimeoutSeconds = 60
    )

    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    while ((Get-Date) -lt $deadline) {
        if (Test-ApiHealthy -HealthUrl $HealthUrl) {
            return $true
        }

        Start-Sleep -Seconds 2
    }

    return $false
}

function Invoke-JsonPost {
    param(
        [Parameter(Mandatory = $true)] [string]$Url,
        [Parameter(Mandatory = $true)] $Body
    )

    $payload = $Body | ConvertTo-Json -Depth 50 -Compress
    return Invoke-RestMethod -Uri $Url -Method Post -ContentType "application/json; charset=utf-8" -Body $payload
}

function Invoke-JsonGet {
    param([Parameter(Mandatory = $true)] [string]$Url)

    return Invoke-RestMethod -Uri $Url -Method Get
}

function Assert-True {
    param(
        [bool]$Condition,
        [string]$Message
    )

    if (-not $Condition) {
        throw $Message
    }
}

function Assert-Status {
    param(
        $Response,
        [string]$Expected
    )

    if ([string]$Response.status -ne $Expected) {
        throw "Expected status '$Expected' but got '$($Response.status)'."
    }
}

function Assert-StringContains {
    param(
        [AllowNull()] [string]$Actual,
        [string]$ExpectedFragment,
        [string]$Label
    )

    if ([string]::IsNullOrWhiteSpace($Actual) -or -not $Actual.Contains($ExpectedFragment)) {
        throw "$Label should contain '$ExpectedFragment'. Actual: '$Actual'"
    }
}

function Assert-AnyVisualizationType {
    param(
        $Response,
        [string]$ExpectedType
    )

    $visualizations = @($Response.visualizations)
    $matched = $false
    foreach ($visualization in $visualizations) {
        if ([string]$visualization.type -eq $ExpectedType) {
            $matched = $true
            break
        }
    }

    if (-not $matched) {
        throw "Expected visualization type '$ExpectedType'."
    }
}

function Get-RequestedTask {
    param($Response)

    $deliveryProperty = $Response.PSObject.Properties["delivery"]
    if ($null -ne $deliveryProperty -and $null -ne $deliveryProperty.Value) {
        $deliveryRequestedTask = $deliveryProperty.Value.PSObject.Properties["requestedTask"]
        if ($null -ne $deliveryRequestedTask -and $null -ne $deliveryRequestedTask.Value) {
            return $deliveryRequestedTask.Value
        }
    }

    $contextProperty = $Response.PSObject.Properties["context"]
    if ($null -eq $contextProperty -or $null -eq $contextProperty.Value) {
        throw "response.context was not found."
    }

    $stepResultsProperty = $contextProperty.Value.PSObject.Properties["stepResults"]
    if ($null -eq $stepResultsProperty) {
        throw "response.context.stepResults was not found."
    }

    $stepResults = @($stepResultsProperty.Value)
    foreach ($step in $stepResults) {
        $dataProperty = $step.PSObject.Properties["data"]
        if ($null -eq $dataProperty -or $null -eq $dataProperty.Value) {
            continue
        }

        $requestedTaskProperty = $dataProperty.Value.PSObject.Properties["requestedTask"]
        if ($null -ne $requestedTaskProperty -and $null -ne $requestedTaskProperty.Value) {
            return $requestedTaskProperty.Value
        }
    }

    throw "requestedTask was not found in response.delivery or response.context.stepResults[*].data."
}

function Assert-RequestedElement {
    param(
        $Response,
        [string]$ExpectedElement
    )

    $requestedTask = Get-RequestedTask -Response $Response

    $elements = @($requestedTask.elements)
    $matched = $false
    foreach ($element in $elements) {
        if ([string]$element -eq $ExpectedElement) {
            $matched = $true
            break
        }
    }

    if (-not $matched) {
        throw "Expected requestedTask.elements to contain '$ExpectedElement'."
    }
}

function Assert-RequestedCityContains {
    param(
        $Response,
        [string]$ExpectedFragment
    )

    $requestedTask = Get-RequestedTask -Response $Response

    $city = [string]$requestedTask.target.city
    if ([string]::IsNullOrWhiteSpace($city) -or -not $city.Contains($ExpectedFragment)) {
        throw "Expected requestedTask.target.city to contain '$ExpectedFragment'. Actual: '$city'"
    }
}

function Assert-PrimaryVisualizationMetric {
    param(
        $Response,
        [string]$ExpectedMetric
    )

    $visualizations = @($Response.visualizations)
    foreach ($visualization in $visualizations) {
        if ($null -eq $visualization.spec) {
            continue
        }

        if ([string]$visualization.spec.encoding.y -eq $ExpectedMetric) {
            return
        }
    }

    throw "Expected a visualization spec encoding.y of '$ExpectedMetric'."
}

function Add-PassedCase {
    param(
        [System.Collections.Generic.List[object]]$Results,
        [string]$Case,
        [string]$Category,
        [hashtable]$Extra = @{}
    )

    $payload = [ordered]@{
        case = $Case
        category = $Category
        status = "passed"
    }

    foreach ($entry in $Extra.GetEnumerator()) {
        $payload[$entry.Key] = $entry.Value
    }

    $Results.Add([pscustomobject]$payload) | Out-Null
}

function Add-FailedCase {
    param(
        [System.Collections.Generic.List[object]]$Results,
        [string]$Case,
        [string]$Category,
        [string]$Error
    )

    $Results.Add([pscustomobject]@{
        case = $Case
        category = $Category
        status = "failed"
        error = $Error
    }) | Out-Null
}

function Invoke-ChatCase {
    param(
        [string]$FileName,
        [string]$Message,
        [scriptblock]$Assertion
    )

    Write-Step $FileName
    $requestPath = Join-Path $OutputDir ($FileName -replace "\.json$", "_request.json")
    Save-Json -Path $requestPath -Value @{ message = $Message }

    $response = Invoke-JsonPost -Url "$BaseUrl/api/chat" -Body @{ message = $Message }
    Save-Json -Path (Join-Path $OutputDir $FileName) -Value $response
    & $Assertion $response
    return $response
}

$apiProject = Join-Path $ProjectRoot "src\WeatherPlanner.Api\WeatherPlanner.Api.csproj"
$healthUrl = "$BaseUrl/health"
$stdoutPath = Join-Path $OutputDir "api_regression_api_stdout.log"
$stderrPath = Join-Path $OutputDir "api_regression_api_stderr.log"
$summaryPath = Join-Path $OutputDir "api_regression_summary.json"
$startedProcess = $null
$results = New-Object System.Collections.Generic.List[object]

New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null

try {
    if (-not (Test-ApiHealthy -HealthUrl $healthUrl)) {
        if (-not $StartApiIfNeeded) {
            throw "API is not healthy at $healthUrl. Re-run with -StartApiIfNeeded or start the API manually."
        }

        Write-Info "API is not healthy. Starting local API process."
        $startedProcess = Start-Process `
            -FilePath "dotnet" `
            -ArgumentList @("run", "--project", $apiProject, "--urls", $BaseUrl) `
            -WorkingDirectory $ProjectRoot `
            -RedirectStandardOutput $stdoutPath `
            -RedirectStandardError $stderrPath `
            -PassThru

        $healthy = Wait-ApiHealthy -HealthUrl $healthUrl -TimeoutSeconds 90
        Assert-True $healthy "API did not become healthy within the timeout."
    }

    $chatCases = @(
        @{
            Name = "chat_time_yesterday.json"
            Message = "查询北京昨天的天气情况"
            Assert = {
                param($response)
                Assert-Status $response "completed"
                Assert-True ($null -ne $response.execution) "execution should exist."
                Assert-True ($null -ne $response.delivery) "delivery should exist."
            }
        },
        @{
            Name = "chat_time_specific_future_report.json"
            Message = "查询北京4月17日的天气，并生成报告"
            Assert = {
                param($response)
                Assert-Status $response "completed"
                Assert-True ($null -ne $response.delivery) "delivery should exist."
                Assert-True ([string]$response.execution.status -eq "completed") "execution status should be completed."
            }
        },
        @{
            Name = "chat_clarification_missing_time_range.json"
            Message = "分析北京和上海温度相关性"
            Assert = {
                param($response)
                Assert-Status $response "needs_clarification"
                Assert-True ($null -ne $response.clarification) "clarification should exist."
                Assert-True (-not [string]::IsNullOrWhiteSpace([string]$response.pendingActionRef)) "pendingActionRef should exist."
                Assert-StringContains -Actual $response.clarification.question -ExpectedFragment "时间范围" -Label "clarification question"
            }
        },
        @{
            Name = "chat_time_explicit_dates_with_horizon_fail.json"
            Message = "分析北京2025年1月3日和2026年9月8日的天气情况，并生成报告"
            Assert = {
                param($response)
                Assert-Status $response "failed"
                Assert-StringContains -Actual $response.error -ExpectedFragment "14" -Label "forecast horizon error"
                Assert-StringContains -Actual $response.error -ExpectedFragment "2026-09-08" -Label "forecast horizon error"
            }
        },
        @{
            Name = "chat_location_tangshan_weekly_precipitation.json"
            Message = "查询唐山未来一周降水量"
            Assert = {
                param($response)
                Assert-Status $response "completed"
                Assert-True ($null -ne $response.delivery) "delivery should exist."
                Assert-RequestedElement -Response $response -ExpectedElement "precipitation"
                Assert-RequestedCityContains -Response $response -ExpectedFragment "唐山"
                Assert-PrimaryVisualizationMetric -Response $response -ExpectedMetric "precipitation"
            }
        },
        @{
            Name = "chat_location_tangshan_weekly_precipitation_mojibake.json"
            Message = "鏌ヨ鍞愬北鏈潵涓€鍛ㄩ檷姘撮噺"
            Assert = {
                param($response)
                Assert-Status $response "completed"
                Assert-True ($null -ne $response.delivery) "delivery should exist."
                Assert-RequestedElement -Response $response -ExpectedElement "precipitation"
                Assert-RequestedCityContains -Response $response -ExpectedFragment "唐山"
                Assert-PrimaryVisualizationMetric -Response $response -ExpectedMetric "precipitation"
            }
        },
        @{
            Name = "chat_location_tangshan_weekly_temperature.json"
            Message = "查询唐山未来一周温度"
            Assert = {
                param($response)
                Assert-Status $response "completed"
                Assert-True ($null -ne $response.delivery) "delivery should exist."
                Assert-RequestedElement -Response $response -ExpectedElement "temperature"
                Assert-RequestedCityContains -Response $response -ExpectedFragment "唐山"
                Assert-PrimaryVisualizationMetric -Response $response -ExpectedMetric "temperature"
            }
        },
        @{
            Name = "chat_location_tangshan_weekly_precipitation_chart.json"
            Message = "查询唐山未来一周降水量，并生成图表"
            Assert = {
                param($response)
                Assert-Status $response "completed"
                Assert-True ($null -ne $response.delivery) "delivery should exist."
                Assert-RequestedElement -Response $response -ExpectedElement "precipitation"
                Assert-RequestedCityContains -Response $response -ExpectedFragment "唐山"
                Assert-PrimaryVisualizationMetric -Response $response -ExpectedMetric "precipitation"
            }
        },
        @{
            Name = "chat_location_qhd_forecast_report.json"
            Message = "提供秦皇岛下周降水量的预测，并生成报告"
            Assert = {
                param($response)
                Assert-Status $response "completed"
                Assert-True ($null -ne $response.delivery) "delivery should exist."
            }
        },
        @{
            Name = "chat_location_qhd_airport_forecast_report.json"
            Message = "提供秦皇岛机场下周降水量的预测，并生成报告"
            Assert = {
                param($response)
                Assert-Status $response "completed"
                Assert-True ($null -ne $response.delivery) "delivery should exist."
                $messageText = [string]$response.message
                Assert-True (-not $messageText.Contains("北京")) "airport alias case should not default to Beijing."
            }
        },
        @{
            Name = "chat_location_coordinate_tomorrow.json"
            Message = "查询东经119.07、北纬39.67这个位置明天的天气"
            Assert = {
                param($response)
                Assert-Status $response "completed"
                Assert-True ($null -ne $response.delivery) "delivery should exist."
                $messageText = [string]$response.message
                Assert-True (-not $messageText.Contains("北京")) "coordinate case should not default to Beijing."
            }
        },
        @{
            Name = "chat_chart_histogram_qhd.json"
            Message = "提供秦皇岛的下周温度，并生成直方图"
            Assert = {
                param($response)
                Assert-Status $response "completed"
                Assert-AnyVisualizationType -Response $response -ExpectedType "histogram_chart"
            }
        },
        @{
            Name = "chat_chart_scatter_qhd_unsupported.json"
            Message = "提供秦皇岛下周温度，并生成散点图"
            Assert = {
                param($response)
                Assert-Status $response "failed"
                Assert-StringContains -Actual $response.error -ExpectedFragment "散点图" -Label "unsupported chart error"
                Assert-StringContains -Actual $response.error -ExpectedFragment "暂不支持" -Label "unsupported chart error"
            }
        },
        @{
            Name = "chat_chart_pie_shenzhen_precipitation.json"
            Message = "统计深圳上周累计降水并生成饼图"
            Assert = {
                param($response)
                Assert-Status $response "completed"
                Assert-AnyVisualizationType -Response $response -ExpectedType "pie_chart"
            }
        },
        @{
            Name = "chat_chart_gauge_beijing_now.json"
            Message = "用仪表盘展示北京当前温度和风速"
            Assert = {
                param($response)
                Assert-Status $response "completed"
                Assert-AnyVisualizationType -Response $response -ExpectedType "gauge_card"
            }
        }
    )

    foreach ($case in $chatCases) {
        try {
            $response = Invoke-ChatCase -FileName $case.Name -Message $case.Message -Assertion $case.Assert
            Add-PassedCase -Results $results -Case $case.Name -Category "chat" -Extra @{
                apiStatus = [string]$response.status
            }
        }
        catch {
            Add-FailedCase -Results $results -Case $case.Name -Category "chat" -Error $_.Exception.Message
            throw
        }
    }

    Write-Step "scheduler_delivery_chain"
    $scheduleRequest = @{
        message = "查询北京和上海上周天气，做相关性分析，以后每周一早上8点都这样做"
    }
    Save-Json -Path (Join-Path $OutputDir "chat_schedule_create_request.json") -Value $scheduleRequest

    $scheduleResponse = Invoke-JsonPost -Url "$BaseUrl/api/chat" -Body $scheduleRequest
    Save-Json -Path (Join-Path $OutputDir "chat_schedule_create.json") -Value $scheduleResponse

    Assert-Status $scheduleResponse "completed"
    Assert-True ($null -ne $scheduleResponse.scheduledTask) "scheduledTask should exist."
    Assert-True ($null -ne $scheduleResponse.scheduledTaskSummary) "scheduledTaskSummary should exist."

    $taskId = [string]$scheduleResponse.scheduledTask.id
    Assert-True (-not [string]::IsNullOrWhiteSpace($taskId)) "scheduled task id should exist."

    $schedulerListResponse = Invoke-JsonGet -Url "$BaseUrl/api/scheduler/list"
    Save-Json -Path (Join-Path $OutputDir "scheduler_list.json") -Value $schedulerListResponse
    $matchedSummary = @($schedulerListResponse.summaries | Where-Object { [string]$_.taskId -eq $taskId })
    Assert-True (@($matchedSummary).Count -ge 1) "scheduler list should contain the created task summary."

    $runNowRequest = @{}
    Save-Json -Path (Join-Path $OutputDir "scheduler_run_now_request.json") -Value $runNowRequest
    $runNowResponse = Invoke-JsonPost -Url "$BaseUrl/api/scheduler/$taskId/run-now" -Body $runNowRequest
    Save-Json -Path (Join-Path $OutputDir "scheduler_run_now.json") -Value $runNowResponse
    Assert-StringContains -Actual $runNowResponse.message -ExpectedFragment "执行" -Label "run-now message"
    Assert-True ($null -ne $runNowResponse.scheduledTaskSummary) "run-now scheduledTaskSummary should exist."
    Assert-True ($null -ne $runNowResponse.execution) "run-now execution should exist."

    $detailResponse = Invoke-JsonGet -Url "$BaseUrl/api/scheduler/$taskId"
    Save-Json -Path (Join-Path $OutputDir "scheduler_task_detail.json") -Value $detailResponse
    Assert-True ($null -ne $detailResponse.summary) "task detail summary should exist."
    Assert-True (@($detailResponse.recentExecutions).Count -ge 1) "task detail should contain recent executions."

    $latestExecutionResponse = Invoke-JsonGet -Url "$BaseUrl/api/scheduler/$taskId/latest-execution"
    Save-Json -Path (Join-Path $OutputDir "scheduler_latest_execution.json") -Value $latestExecutionResponse
    Assert-True ($null -ne $latestExecutionResponse.latestExecution) "latest execution should exist."
    Assert-True (-not [string]::IsNullOrWhiteSpace([string]$latestExecutionResponse.latestExecution.status)) "latest execution status should exist."

    Add-PassedCase -Results $results -Case "scheduler_delivery_chain" -Category "scheduler" -Extra @{
        taskId = $taskId
        latestExecutionStatus = [string]$latestExecutionResponse.latestExecution.status
    }

    $summary = [pscustomobject]@{
        generatedAt = (Get-Date).ToString("o")
        baseUrl = $BaseUrl
        outputDir = $OutputDir
        total = $results.Count
        passed = @($results | Where-Object { $_.status -eq "passed" }).Count
        failed = @($results | Where-Object { $_.status -eq "failed" }).Count
        startedApi = ($startedProcess -ne $null)
        cases = $results
    }

    Save-Json -Path $summaryPath -Value $summary
    Write-Info "API regression completed. Summary: $summaryPath"
}
finally {
    if ($startedProcess -ne $null -and -not $startedProcess.HasExited) {
        Write-Info "Stopping local API process started by the regression script."
        Stop-Process -Id $startedProcess.Id -Force
    }
}
