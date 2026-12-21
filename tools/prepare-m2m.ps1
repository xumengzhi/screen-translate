[CmdletBinding()]
param(
    [string]$Workspace = (Join-Path $PSScriptRoot '..\artifacts\benchmarks\bilingual'),
    [string]$BaseRuntime = (Join-Path $PSScriptRoot '..\artifacts\translation-runtime')
)

# Developer-only conversion. Never invoke this on application startup.
$ErrorActionPreference = 'Stop'
$raw = Join-Path $Workspace 'upstream'
$runtime = Join-Path $Workspace 'translation-runtime'
$converter = Join-Path $Workspace 'venv\Scripts\ct2-transformers-converter.exe'
$model = Join-Path $runtime 'model'
if (!(Test-Path -LiteralPath $converter)) { throw "Missing converter: $converter" }
if (!(Test-Path -LiteralPath "$BaseRuntime\python.exe")) { throw 'Prepare the base translation runtime first.' }
if (Test-Path -LiteralPath $model) { throw "Model directory exists. Use a separate workspace: $model" }
[void](New-Item -ItemType Directory -Force -Path $raw)
$files = @{
    'README.md' = '1fd660f130aedc5ecf1796b47ab47d43d3c4b36541f5387b7adb3df75cb5dfdb'
    'config.json' = 'df0ae43e4e4b0d7e3c97b7f447857a70ef6b6a2aa1f145cedbcc730d95f67134'
    'generation_config.json' = 'aed76366507333ddbb8bd49960f23c82fe6446b3319a46a54befdb45324ccf61'
    'pytorch_model.bin' = 'd907ea45e4e4b9db163382a6674f6218b3c59566fe06d77f4055c208b4e87ed1'
    'sentencepiece.bpe.model' = 'd8f7c76ed2a5e0822be39f0a4f95a55eb19c78f4593ce609e2edbc2aea4d380a'
    'special_tokens_map.json' = 'c1a4f86c3874d279ae1b2a05162858db5dd6c61665d84223ed886cbcff08fda6'
    'tokenizer_config.json' = 'a53e6aa83da0b82565ed90c3849056307a9453843322ac5b8439ec4b9497fe48'
    'vocab.json' = 'b6e77e474aeea8f441363aca7614317c06381f3eacfe10fb9856d5081d1074cc'
    'LICENSE' = '52412d7bc7ce4157ea628bbaacb8829e0a9cb3c58f57f99176126bc8cf2bfc85'
}
foreach ($name in $files.Keys) {
    $path = Join-Path $raw $name
    if (!(Test-Path -LiteralPath $path)) {
        if ($name -eq 'LICENSE') {
            $license = Invoke-RestMethod 'https://api.github.com/repos/facebookresearch/fairseq/git/blobs/b96dcb0480a0b0be0727976e5202a1e7b23edc3f'
            [IO.File]::WriteAllBytes($path, [Convert]::FromBase64String($license.content))
        } else {
            $url = "https://modelscope.cn/models/facebook/m2m100_418M/resolve/master/$name"
            & curl.exe -fsSL --retry 2 --max-time 900 $url -o "$path.part"
            if ($LASTEXITCODE -ne 0) { throw "Download failed: $name" }
            if ((Get-FileHash -LiteralPath "$path.part").Hash -ne $files[$name]) { throw "Hash mismatch: $name" }
            Move-Item -LiteralPath "$path.part" -Destination $path
        }
    }
    if ((Get-FileHash -LiteralPath $path).Hash -ne $files[$name]) { throw "Hash mismatch: $name" }
}

& $converter --model $raw --output_dir $model --quantization int8 --copy_files sentencepiece.bpe.model
if ($LASTEXITCODE -ne 0) { throw 'M2M100 conversion failed.' }
Copy-Item -LiteralPath "$raw\LICENSE", "$raw\README.md" -Destination $model
Get-ChildItem -LiteralPath $BaseRuntime | Where-Object { $_.Name -notin 'model','THIRD_PARTY_NOTICES.md' } |
    Copy-Item -Destination $runtime -Recurse
$notices = Join-Path $runtime 'THIRD_PARTY_NOTICES.md'
Get-Content "$BaseRuntime\THIRD_PARTY_NOTICES.md" -Encoding UTF8 | Where-Object { $_ -notmatch 'Argos' } |
    Set-Content -LiteralPath $notices -Encoding UTF8
Add-Content -LiteralPath $notices -Encoding UTF8 -Value '- facebook/m2m100_418M (MIT), converted locally to INT8 with CTranslate2. See model/LICENSE and model/README.md. Source: https://modelscope.cn/models/facebook/m2m100_418M'
Get-FileHash -LiteralPath "$model\model.bin"
