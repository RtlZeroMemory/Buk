# What this file is: the merge train of the Buk repository harness (commands
# train-enqueue, train-leave, train-status and train; buk.ps1 dot-sources it after
# harness-state.ps1).
# What it does: queues reviewed slice candidates, stacks them in queue order on
# origin/main in a dedicated train worktree with a per-position review carry-over
# proof, runs one full S3 on the combined tree under the S3 slot, writes a train
# receipt bound to the exact stack and lands it in one atomic push (every member
# branch copy by a pinned lease, and main as a fast-forward). A red train never
# moves main.
# Why and how: code slices landing in parallel each paid a full S3 after every
# other code landing. The train batches them without weakening a gate: every
# member's review carries over by patch identity to its stack position, the
# combined tree runs the members' full profile with the harness of origin/main
# (members that touch the harness or other wide-blast-radius paths land solo),
# and land re-verifies the whole stack from Git objects. Attribution on red, the
# flake quarantine, the richer entry gate and the metrics summary belong to
# HARNESS-TRAIN-002.

$script:TrainEntrySchema = 'buk.train-entry.v1'
$script:TrainReceiptSchema = 'buk.train-receipt.v1'
$script:TrainBranch = 'train/stack'
# Paths whose slices land solo (never in a train): the harness, the profiles,
# the validation policy and its path lists, the hashed code standards, and the
# shared build and restore definitions as a path-based superset of what
# Get-SharedBuildInputs hashes (any Directory.Build/Packages/Solution file,
# NuGet.Config or packages.lock.json at any depth; root props/targets, global.json,
# Buk.sln and the tool manifest). Matched ignoring case.
$script:TrainSoloPattern = '^tools/|^development/(agent-workflow-profiles\.json|validation-policy\.md|buk-code-standards\.md|buk-stdlib-code-standards\.md|fsharp-code-standards\.md)$|(^|/)(Directory\.(Build|Packages|Solution)\.[^/]+|NuGet\.Config|packages\.lock\.json)$|^(global\.json|Buk\.sln|\.config/dotnet-tools\.json|[^/]+\.(props|targets))$'
# Self-tests replace these four: the train worktree location, the entry gate, the
# grants of the combined tree and the hand-off to the train worktree's harness.
$script:TrainWorktreeOverride = $null
$script:TrainEntryGate = { param([bool] $DocsMember) if ($DocsMember) { Invoke-Truth; Invoke-DiffCheck } else { Invoke-Check } }
# The combined tree's Std authority grants (decision HT5), for a profile whose
# numeric-policy step needs them; running `train` is the explicit act of granting.
$script:TrainGrants = { param([string] $ProfileName, $ProfileData) if ('numeric-policy' -cin @($ProfileData.rootSteps)) { [ordered]@{ scope = 'lib'; passes = (Invoke-Grants '') } } else { $null } }
$script:TrainContinuation = {
    param([string] $TrainRoot)
    $exitCode = Invoke-HarnessProcess $TrainRoot @('train', '-WaitMinutes', "$($script:SlotWaitMinutes)")
    if ($exitCode -ne 0) { throw "the train in $TrainRoot failed (exit $exitCode); origin/main moved only if it printed LANDED" }
}

function Get-TrainDirectory { return Join-Path (Get-S3SlotDirectory) 'buk-train' }
function Get-TrainQueueDirectory { return Join-Path (Get-TrainDirectory) 'queue' }

# The train worktree: <parent of the main checkout>/Buk-worktrees/.train (a name
# slice-start can never create, since slice IDs start with a letter or digit).
function Get-TrainWorktreePath {
    if ($script:TrainWorktreeOverride) { return [IO.Path]::GetFullPath($script:TrainWorktreeOverride) }
    $mainCheckout = Split-Path -Parent (Get-S3SlotDirectory)
    return [IO.Path]::GetFullPath((Join-Path (Join-Path (Split-Path -Parent $mainCheckout) 'Buk-worktrees') '.train'))
}

# One train at a time per clone: the outer `train` process (and a train land
# retry) holds an exclusive handle on buk-train/train.lock for its whole life, so
# nothing prepares or changes the train worktree under a running train.
function Enter-TrainLock {
    $directory = Get-TrainDirectory
    New-Item -ItemType Directory -Force -Path $directory | Out-Null
    try { return [IO.File]::Open((Join-Path $directory 'train.lock'), [IO.FileMode]::OpenOrCreate, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None) }
    catch [IO.IOException] { if (Test-S3SlotHeldFailure $_.Exception) { throw 'a train is running in this clone (buk-train/train.lock is held); wait for it to finish or stop its process tree' } else { throw } }
}

function Test-TrainRunning {
    try { (Enter-TrainLock).Dispose(); return $false }
    catch { if ($_.Exception.Message -like 'a train is running*') { return $true } else { throw } }
}

# The remote copy of a member branch: absent ($null) or an earlier version of the
# queued head (returned); anything else is another writer's push and refused.
function Get-TrainRemoteCopy([string] $Branch, [string] $Head) {
    $remoteCopy = Get-RemoteTip "refs/heads/$Branch"
    if ($remoteCopy -and $remoteCopy -cne $Head) {
        $earlier = try { $null = Invoke-HarnessGit @('merge-base', '--is-ancestor', $remoteCopy, $Head); $true } catch { $false }
        if (-not $earlier) { throw "the remote copy of $Branch ($remoteCopy) is not an earlier version of the queued head; reconcile that branch copy" }
    }
    return $remoteCopy
}

# The train worktree runs a train only for the outer `train` process that holds
# the train lock: it publishes a token in buk-train/train.owner and in the child's
# environment. A `train` typed inside the train worktree has neither.
function Assert-TrainOwnedByParent {
    $owner = Join-Path (Get-TrainDirectory) 'train.owner'
    $token = $env:BUK_TRAIN_TOKEN
    if (-not $token -or -not (Test-TrainRunning) -or -not (Test-Path -LiteralPath $owner -PathType Leaf) -or ([IO.File]::ReadAllText($owner).Trim()) -cne $token) {
        throw 'the train worktree runs only the train its outer process started; run train from a slice or main checkout'
    }
}

# Review snapshot paths: repository-relative files under .buk/reviews/, never a
# rooted, drive-qualified or parent-escaping path.
function Assert-TrainReviewPath([string] $Path) {
    if ($Path -cnotmatch '\A\.buk/reviews/[^\\:]+\z' -or @($Path.Split('/') | Where-Object { $_ -ceq '..' -or $_ -ceq '.' -or $_ -ceq '' }).Count) { throw "review file is not a path under .buk/reviews/: $Path" }
}

function Get-TrainSoloPaths([string[]] $Paths) { return @($Paths | Where-Object { $_ -imatch $script:TrainSoloPattern }) }

# A member branch is a slice branch: never main or the train's own branch, whose
# refs landing moves (a member push to main would land an unvalidated prefix).
function Assert-TrainMemberBranch([string] $Branch) {
    if (-not $Branch -or $Branch -ieq 'main' -or $Branch -ieq $script:TrainBranch -or $Branch -cmatch '^(refs/|-)' -or $Branch -cmatch '\s') { throw "'$Branch' is not a slice branch a train member may use" }
}

# A code member's profile builds and tests: a train always runs a full profile.
function Assert-TrainProfile([string] $ProfileName, $ProfileData) {
    if ($null -eq $ProfileData) { throw "unknown validation profile '$ProfileName'" }
    if ($ProfileName -ceq 'docs') { return }
    $steps = New-OrdinalSet $ProfileData.rootSteps
    if (-not ($steps.Contains('release-build') -and $steps.Contains('tests'))) { throw "profile '$ProfileName' does not build and test; a train member declares docs or a full profile, and other slices land alone" }
}

# Queue entries in queue order (file names start with the enqueue time).
function Get-TrainQueue {
    $directory = Get-TrainQueueDirectory
    if (-not (Test-Path -LiteralPath $directory -PathType Container)) { return @() }
    return @(Get-ChildItem -LiteralPath $directory -Filter '*.json' -File | Sort-Object Name | ForEach-Object {
        [pscustomobject]@{ name = $_.BaseName; path = $_.FullName; files = Join-Path $directory $_.BaseName; entry = Read-Json $_.FullName }
    })
}

function Remove-TrainEntry($Item) {
    if (Test-Path -LiteralPath $Item.path) { Remove-Item -LiteralPath $Item.path -Force }
    if (Test-Path -LiteralPath $Item.files) { Remove-Item -LiteralPath $Item.files -Recurse -Force }
}

# Enqueues the current clean slice branch: its admitted review for the declared
# profile, its patch identity, the profile's path coverage, no solo path, linear
# history and the entry gate. The review files are snapshotted into the queue, so
# the train re-admits exactly the reviewed attestation and reports.
function Invoke-TrainEnqueue([string] $ReviewPath, [string] $ProfileName) {
    if (-not $ReviewPath -or -not $ProfileName) { throw 'train-enqueue requires -Profile <docs or a full profile> -ReviewReport <review JSON>' }
    $branch = Get-CurrentBranch
    Assert-TrainMemberBranch $branch
    if (-not (Test-CleanWorktree)) { throw 'train-enqueue requires a clean worktree; commit the complete reviewed slice first' }
    $slice = Get-ActiveSlice $branch
    $id = if ($slice) { $slice.id } else { $branch }
    if (@(Get-TrainQueue | Where-Object { $_.entry.branch -ceq $branch }).Count) { throw "$branch is already queued; run train-leave first" }
    $identity = Get-CandidateIdentity -Fetch
    $profileData = (Read-Profiles).profiles.$ProfileName
    Assert-TrainProfile $ProfileName $profileData
    $changed = @(Get-ChangedPaths $identity.baseIdentity $identity.treeIdentity)
    $solo = @(Get-TrainSoloPaths $changed)
    if ($solo.Count) { throw "the slice lands solo (it changes $(@($solo | Select-Object -First 5) -join ', ')); validate and land it alone" }
    Assert-ProfileCoversChanges $ProfileName $profileData $changed $identity.baseIdentity
    Assert-LinearSliceHistory $identity.baseIdentity
    $null = Get-TrainRemoteCopy $branch (Invoke-HarnessGit @('rev-parse', 'HEAD')).Trim()
    $review = Read-ReviewEvidence $ReviewPath $ProfileName $identity
    & $script:TrainEntryGate ($ProfileName -ceq 'docs')
    Assert-SameIdentity $identity (Get-CandidateIdentity)
    $relative = @(@((Get-RelativePath $review.attestation)) + @($review.reports | ForEach-Object { $_.report }) + @(if ($review.preReview) { $review.preReview.report }) | Select-Object -Unique)
    foreach ($path in $relative) { Assert-TrainReviewPath $path }
    $name = '{0:D19}-{1}' -f [DateTime]::UtcNow.Ticks, ($id -replace '[^A-Za-z0-9._-]', '-')
    $store = Join-Path (Get-TrainQueueDirectory) $name
    $files = @(foreach ($path in $relative) {
        $destination = Join-Path $store $path
        New-Item -ItemType Directory -Force -Path (Split-Path -Parent $destination) | Out-Null
        Copy-Item -LiteralPath (Join-Path $script:RepositoryRoot $path) -Destination $destination
        [ordered]@{ path = $path; sha256 = Get-FileSha256 $destination }
    })
    $entry = [ordered]@{
        schemaVersion = $script:TrainEntrySchema; id = $id; branch = $branch; head = (Invoke-HarnessGit @('rev-parse', 'HEAD')).Trim()
        baseIdentity = $identity.baseIdentity; trackedContentDigest = $identity.trackedContentDigest; treeIdentity = $identity.treeIdentity
        patchIdentity = Get-PatchIdentity $identity.baseIdentity $identity.treeIdentity; profile = $ProfileName
        attestation = Get-RelativePath $review.attestation; files = $files; enqueuedUtc = [DateTimeOffset]::UtcNow.ToString('O')
    }
    # The entry file appears last and atomically, so a train never sees a partial entry.
    Write-HarnessJson (Join-Path (Get-TrainQueueDirectory) "$name.json") $entry
    Write-Host "QUEUED $id ($branch at $($entry.head), patch identity $($entry.patchIdentity), profile $ProfileName) as $name"
    return $name
}

function Invoke-TrainLeave([string] $Id) {
    $branch = Get-CurrentBranch
    $items = @(Get-TrainQueue | Where-Object { if ($Id) { $_.entry.id -ceq $Id } else { $_.entry.branch -ceq $branch } })
    if (-not $items.Count) { throw "no queued train member for $(if ($Id) { $Id } else { $branch })" }
    if (Test-TrainRunning) { Write-Warning 'a train is running and has already read the queue; the member may still land in that train' }
    foreach ($item in $items) { Remove-TrainEntry $item; Write-Host "LEFT the train: $($item.entry.id) ($($item.name))" }
}

function Show-TrainStatus {
    $items = @(Get-TrainQueue)
    Write-Output "train queue $($items.Count) member(s); worktree $(Get-TrainWorktreePath); S3 slot $(Get-S3SlotStatus)"
    foreach ($item in $items) {
        $head = try { (Invoke-HarnessGit @('rev-parse', '--verify', '--quiet', "refs/heads/$($item.entry.branch)")).Trim() } catch { '' }
        $state = if ($head -ceq $item.entry.head) { 'ready' } else { 'branch moved (leaves at the next train)' }
        Write-Output ('  {0} {1,-28} {2,-10} {3}' -f $item.name, $item.entry.id, $item.entry.profile, $state)
    }
    $ejected = Join-Path (Get-TrainDirectory) 'ejected'
    if (Test-Path -LiteralPath $ejected -PathType Container) {
        foreach ($file in @(Get-ChildItem -LiteralPath $ejected -Filter '*.json' -File | Sort-Object Name | Select-Object -Last 10)) {
            $record = Read-Json $file.FullName
            Write-Output "  ejected $($record.id) at $($record.ejectedUtc): $($record.reason)"
        }
    }
}

# One queue entry joins the stack at $Top: its branch still at the queued head,
# its recorded identity and patch identity consistent with Git, no solo path,
# linear history, the review snapshot unchanged and re-admitted for the reviewed
# identity, the profile's path coverage under the list at $Remote, no collision
# with upstream or earlier members, and after the cherry-pick the same patch
# identity at its position. Any failure throws (the caller ejects the member).
function Add-TrainMember($Item, [string] $Top, [int] $Position, [string] $Remote) {
    $entry = $Item.entry
    if (-not (Test-Ordinal $entry.schemaVersion $script:TrainEntrySchema)) { throw 'unknown queue entry schema' }
    Assert-TrainMemberBranch $entry.branch
    foreach ($file in @($entry.files)) { Assert-TrainReviewPath $file.path }
    if ($entry.attestation -cnotin @($entry.files | ForEach-Object { $_.path })) { throw 'the attestation is not part of the review snapshot' }
    $head = try { (Invoke-HarnessGit @('rev-parse', '--verify', '--quiet', "refs/heads/$($entry.branch)^{commit}")).Trim() } catch { '' }
    if ($head -cne $entry.head) { throw "branch $($entry.branch) moved after entry (queued $($entry.head), now $(if ($head) { $head } else { 'absent' }))" }
    # The remote branch copy is absent or an earlier version of this slice; landing
    # replaces it by a lease pinned to exactly this commit.
    $remoteCopy = Get-TrainRemoteCopy $entry.branch $head
    if ((Invoke-HarnessGit @('rev-parse', "$head^{tree}")).Trim() -cne $entry.treeIdentity) { throw 'the queued tree is not the tree of the queued head' }
    try { $null = Invoke-HarnessGit @('merge-base', '--is-ancestor', $entry.baseIdentity, $head) } catch { throw 'the queued base is not an ancestor of the queued head' }
    if ((Get-PatchIdentity $entry.baseIdentity $entry.treeIdentity) -cne $entry.patchIdentity) { throw 'the queued patch identity does not match the queued base and tree' }
    $merges = @((Invoke-HarnessGit @('rev-list', '--min-parents=2', "$($entry.baseIdentity)..$head")).Split("`n", [StringSplitOptions]::RemoveEmptyEntries))
    if ($merges.Count) { throw "merge commit $($merges[0].Trim()) in the member's history" }
    $changed = @(Get-ChangedPaths $entry.baseIdentity $entry.treeIdentity)
    $solo = @(Get-TrainSoloPaths $changed)
    if ($solo.Count) { throw "the member lands solo ($(@($solo | Select-Object -First 5) -join ', '))" }
    $profileData = (Read-Profiles).profiles.($entry.profile)
    Assert-TrainProfile $entry.profile $profileData
    Assert-ProfileCoversChanges $entry.profile $profileData $changed $Remote
    foreach ($file in @($entry.files)) {
        $source = Join-Path $Item.files $file.path
        if (-not (Test-Path -LiteralPath $source -PathType Leaf) -or (Get-FileSha256 $source) -cne $file.sha256) { throw "the review snapshot changed: $($file.path)" }
        $destination = Join-Path $script:RepositoryRoot $file.path
        if ((Test-Path -LiteralPath $destination -PathType Leaf) -and (Get-FileSha256 $destination) -cne $file.sha256 -and $script:TrainReviewPaths.Contains($file.path)) { throw "review file $($file.path) collides with an earlier member's" }
        New-Item -ItemType Directory -Force -Path (Split-Path -Parent $destination) | Out-Null
        Copy-Item -LiteralPath $source -Destination $destination -Force
        [void] $script:TrainReviewPaths.Add($file.path)
    }
    $reviewed = [ordered]@{ baseIdentity = $entry.baseIdentity; trackedContentDigest = $entry.trackedContentDigest; treeIdentity = $entry.treeIdentity }
    $review = Read-ReviewEvidence (Join-Path $script:RepositoryRoot $entry.attestation) $entry.profile $reviewed
    $null = Assert-ReviewCarryOverPaths $reviewed $Top
    try { $null = Invoke-HarnessGit @('cherry-pick', '--allow-empty', '--no-rerere-autoupdate', "$($entry.baseIdentity)..$head") }
    catch {
        try { $null = Invoke-HarnessGit @('cherry-pick', '--abort') } catch { }
        try { $null = Invoke-HarnessGit @('cherry-pick', '--quit') } catch { }
        throw "the member's commits do not apply at position ${Position}: $($_.Exception.Message)"
    }
    $stackCommit = (Invoke-HarnessGit @('rev-parse', 'HEAD')).Trim()
    $stackTree = (Invoke-HarnessGit @('rev-parse', 'HEAD^{tree}')).Trim()
    $proof = Assert-ReviewCarryOver $reviewed $Top $stackTree
    return [ordered]@{
        position = $Position; id = $entry.id; branch = $entry.branch; entry = $Item.name; queuedHead = $head; remoteCopy = $remoteCopy; enqueuedUtc = $entry.enqueuedUtc
        profile = $entry.profile; reviewedIdentity = $reviewed; patchIdentity = $proof.patchIdentity; stackBase = $Top; stackCommit = $stackCommit; stackTree = $stackTree
        commits = @((Invoke-HarnessGit @('rev-list', '--reverse', "$Top..$stackCommit")).Split("`n", [StringSplitOptions]::RemoveEmptyEntries) | ForEach-Object { $_.Trim() })
        review = $review
    }
}

# `train`: outside the train worktree it prepares that worktree at the freshly
# fetched origin/main and hands the whole run to a fresh harness process there, so
# the train runs the gates of the origin/main it lands on. Inside, Invoke-TrainRun.
# The outer process holds the train lock for its whole life and binds its process
# tree first, so killing `train` stops the train it started (as land -Rebase does).
function Invoke-Train {
    Assert-PushPreconditions 'train'
    $trainRoot = Get-TrainWorktreePath
    if ([string]::Equals([IO.Path]::GetFullPath($script:RepositoryRoot).TrimEnd('\', '/'), $trainRoot.TrimEnd('\', '/'), [StringComparison]::OrdinalIgnoreCase)) {
        Assert-TrainOwnedByParent
        # Single use: no process this train starts inherits the token.
        Remove-Item Env:BUK_TRAIN_TOKEN -ErrorAction SilentlyContinue
        return Invoke-TrainRun
    }
    $lock = Enter-TrainLock
    $owner = Join-Path (Get-TrainDirectory) 'train.owner'
    try {
        $env:BUK_TRAIN_TOKEN = [guid]::NewGuid().ToString('N')
        [IO.File]::WriteAllText($owner, $env:BUK_TRAIN_TOKEN)
        Enable-ProcessTreeKillOnExit
        $remote = Update-OriginMain
        if (-not (Test-Path -LiteralPath (Join-Path $trainRoot '.git'))) {
            try { $null = Invoke-HarnessGit @('worktree', 'add', '--detach', $trainRoot, $remote) }
            catch { throw "the train worktree $trainRoot cannot be created (if it was deleted by hand, run git worktree prune): $($_.Exception.Message)" }
        }
        else {
            $common = [IO.Path]::GetFullPath((Invoke-HarnessGit @('rev-parse', '--path-format=absolute', '--git-common-dir') -Root $trainRoot).Trim())
            if (-not [string]::Equals($common, (Get-S3SlotDirectory), [StringComparison]::OrdinalIgnoreCase)) { throw "$trainRoot is not a worktree of this clone" }
            $branch = (Invoke-HarnessGit @('branch', '--show-current') -Root $trainRoot).Trim()
            if ($branch -and $branch -cne $script:TrainBranch) { throw "$trainRoot is on branch $branch, so it is not the train worktree; move it away" }
            # A train killed mid cherry-pick leaves sequencer state behind.
            try { $null = Invoke-HarnessGit @('cherry-pick', '--quit') -Root $trainRoot } catch { }
            $null = Invoke-HarnessGit @('checkout', '--quiet', '--force', '--detach', $remote) -Root $trainRoot
            $null = Invoke-HarnessGit @('clean', '-fdq') -Root $trainRoot
        }
        Write-Host "TRAIN worktree $trainRoot at origin/main $remote; the train continues in its harness"
        & $script:TrainContinuation $trainRoot
    }
    finally {
        Remove-Item Env:BUK_TRAIN_TOKEN -ErrorAction SilentlyContinue
        if (Test-Path -LiteralPath $owner) { Remove-Item -LiteralPath $owner -Force }
        $lock.Dispose()
    }
}

# The train proper, in the train worktree at origin/main, holding the S3 slot for
# the whole run: stack the queue (ejecting members that fail their entry proof),
# run the full profile once on the combined tree, write the train receipt and land
# it. A red run throws with main and the queue unchanged.
function Invoke-TrainRun {
    $slot = Enter-S3Slot 'train' $script:SlotWaitMinutes
    Enable-ProcessTreeKillOnExit
    try {
        $remote = Update-OriginMain
        if ((Invoke-HarnessGit @('rev-parse', 'HEAD')).Trim() -cne $remote) { throw "origin/main advanced to $remote after the train worktree was prepared; run train again" }
        $null = Invoke-HarnessGit @('checkout', '--quiet', '-B', $script:TrainBranch, $remote)
        if (-not (Test-CleanWorktree)) { throw 'the train worktree is not clean' }
        $queue = @(Get-TrainQueue)
        if (-not $queue.Count) { Write-Host 'TRAIN queue is empty'; return $null }
        # The train profile is the declared full profile of the oldest code member;
        # code members declaring another full profile wait for a later train, and an
        # entry whose profile is neither docs nor a full profile is ejected.
        $profiles = (Read-Profiles).profiles
        $members = [Collections.Generic.List[object]]::new()
        $ejections = [Collections.Generic.List[object]]::new()
        $eject = {
            param($Item, [string] $Reason)
            $ejection = [ordered]@{ id = $Item.entry.id; branch = $Item.entry.branch; entry = $Item.name; reason = $Reason; ejectedUtc = [DateTimeOffset]::UtcNow.ToString('O') }
            Write-HarnessJson (Join-Path (Get-TrainDirectory) "ejected/$($Item.name).json") $ejection
            Remove-TrainEntry $Item
            $ejections.Add($ejection)
            Write-Host "TRAIN ejected $($Item.entry.id): $Reason (fix the cause; if the tree changes, get the reviews rechecked; then enqueue again)"
        }
        $valid = [Collections.Generic.List[object]]::new()
        foreach ($item in $queue) {
            try { Assert-TrainProfile $item.entry.profile $profiles.($item.entry.profile); $valid.Add($item) } catch { & $eject $item $_.Exception.Message }
        }
        $code = @($valid | Where-Object { $_.entry.profile -cne 'docs' })
        if (-not $code.Count) { throw 'the queue holds no code member with a full profile; a docs-only slice lands alone with validate -Profile docs' }
        $profileName = $code[0].entry.profile
        $script:TrainReviewPaths = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
        $top = $remote
        foreach ($item in $valid) {
            if ($item.entry.profile -cne 'docs' -and $item.entry.profile -cne $profileName) { Write-Host "TRAIN skips $($item.entry.id): profile $($item.entry.profile) waits for a $($item.entry.profile) train"; continue }
            try { $member = Add-TrainMember $item $top ($members.Count + 1) $remote }
            catch {
                $reason = $_.Exception.Message
                $null = Invoke-HarnessGit @('reset', '--hard', '--quiet', $top)
                & $eject $item $reason
                continue
            }
            $members.Add($member)
            $top = $member.stackCommit
            Write-Host "TRAIN position $($member.position): $($member.id) ($($member.commits.Count) commit(s), patch identity $($member.patchIdentity))"
        }
        if (-not @($members | Where-Object { $_.profile -cne 'docs' }).Count) { throw 'no code member remained after the entry proofs; nothing lands (docs members stay queued)' }
        $profileData = (Read-Profiles).profiles.$profileName
        $identity = Get-CandidateIdentity
        if ($identity.baseIdentity -cne $remote -or $identity.treeIdentity -cne (Invoke-HarnessGit @('rev-parse', "$top^{tree}")).Trim()) { throw 'the train candidate is not the stack on origin/main' }
        $grants = & $script:TrainGrants $profileName $profileData
        Assert-SameIdentity $identity (Get-CandidateIdentity)
        Write-Host "TRAIN S3 of $($members.Count) member(s) on tree $($identity.treeIdentity) with profile $profileName"
        $run = Invoke-ProfileRun $profileName $profileData $identity
        $prior = $remote
        foreach ($member in $members) {
            Assert-TruthEvidence ([ordered]@{ baseIdentity = $prior; treeIdentity = $member.stackTree }) $member.review $run.results
            Assert-ReviewUnchanged $member.review $member.profile $member.reviewedIdentity
            $prior = $member.stackCommit
        }
        Assert-SameIdentity $identity (Get-CandidateIdentity)
        $completed = [DateTimeOffset]::UtcNow
        $receiptPath = Join-Path $script:RepositoryRoot ".buk/receipts/train/$($identity.baseIdentity)-$($identity.trackedContentDigest).json"
        Write-HarnessJson $receiptPath ([ordered]@{
            schemaVersion = $script:TrainReceiptSchema; result = 'passed'; profile = $profileName; profileIdentity = Get-JsonIdentity $profileData
            baseIdentity = $identity.baseIdentity; trackedContentDigest = $identity.trackedContentDigest; treeIdentity = $identity.treeIdentity; stackTop = $top
            members = @($members); ejections = @($ejections); grants = $grants; toolchain = $run.toolchain; toolchainIdentity = $run.toolchainIdentity; results = $run.results
            startedUtc = $run.startedUtc; completedUtc = $completed.ToString('O')
            metrics = [ordered]@{ members = $members.Count; fullRuns = 1; ejections = $ejections.Count; queueSeconds = @($members | ForEach-Object { [ordered]@{ id = $_.id; seconds = [int] ($completed - [DateTimeOffset]::Parse($_.enqueuedUtc, [Globalization.CultureInfo]::InvariantCulture)).TotalSeconds } }) }
        })
        Write-Host "RECEIPT $receiptPath (train)"
        Invoke-TrainLand $receiptPath
        return $receiptPath
    }
    finally { Exit-S3Slot $slot }
}

# Train receipt verification (land): exact successful steps of the unchanged full
# profile and toolchain; members in order, each one's commits exactly the range
# above the member below it (so no commit is unlisted and no listed member is
# empty), its recorded tree the tree of its top commit, its review carried over by
# patch identity to that position with no collision, its path coverage and no
# solo path, its review unchanged and its truth claims executed; the last member's
# top is the stack top whose tree is the combined tree; test and numeric evidence intact.
function Assert-PublishableTrainReceipt($Receipt) {
    if (-not (Test-Ordinal $Receipt.schemaVersion $script:TrainReceiptSchema) -or -not (Test-Ordinal $Receipt.result 'passed')) { throw "land requires a passing $($script:TrainReceiptSchema) receipt" }
    $profileData = Assert-ReceiptProfileRun $Receipt
    if ($Receipt.profile -ceq 'docs') { throw 'a train runs a full profile' }
    Assert-TrainProfile $Receipt.profile $profileData
    $members = @($Receipt.members)
    if (-not $members.Count -or -not @($members | Where-Object { $_.profile -cne 'docs' }).Count) { throw 'a train needs at least one code member' }
    if (@($members | Group-Object { $_.branch.ToLowerInvariant() } | Where-Object Count -GT 1).Count) { throw 'a branch appears twice in the train' }
    $prior = $Receipt.baseIdentity
    for ($index = 0; $index -lt $members.Count; $index++) {
        $member = $members[$index]
        Assert-TrainMemberBranch $member.branch
        if ($member.position -ne ($index + 1)) { throw "train member $($member.id) is not at position $($index + 1)" }
        if ($member.profile -cne 'docs' -and $member.profile -cne $Receipt.profile) { throw "train member $($member.id) declares profile $($member.profile), not $($Receipt.profile)" }
        if ($member.stackBase -cne $prior) { throw "train member $($member.id) does not sit on the member below it" }
        try { $null = Invoke-HarnessGit @('merge-base', '--is-ancestor', $prior, $member.stackCommit) } catch { throw "train member $($member.id) is not stacked on $prior" }
        $range = @((Invoke-HarnessGit @('rev-list', '--reverse', "$prior..$($member.stackCommit)")).Split("`n", [StringSplitOptions]::RemoveEmptyEntries) | ForEach-Object { $_.Trim() })
        if (-not $range.Count -or (Get-JsonIdentity @($range)) -cne (Get-JsonIdentity @($member.commits))) { throw "train member $($member.id) lists commits that are not exactly its range in the stack" }
        if (@((Invoke-HarnessGit @('rev-list', '--min-parents=2', "$prior..$($member.stackCommit)")).Split("`n", [StringSplitOptions]::RemoveEmptyEntries)).Count) { throw "train member $($member.id) contains a merge commit" }
        if ((Invoke-HarnessGit @('rev-parse', "$($member.stackCommit)^{tree}")).Trim() -cne $member.stackTree) { throw "train member $($member.id) records a tree that is not its stack position" }
        if ((Invoke-HarnessGit @('rev-parse', "$($member.queuedHead)^{tree}")).Trim() -cne $member.reviewedIdentity.treeIdentity) { throw "train member $($member.id) records a queued head that is not its reviewed tree" }
        if ($member.remoteCopy -and $member.remoteCopy -cne $member.queuedHead) {
            try { $null = Invoke-HarnessGit @('merge-base', '--is-ancestor', $member.remoteCopy, $member.queuedHead) } catch { throw "train member $($member.id) records a remote copy that is not an earlier version of its queued head" }
        }
        $proof = Assert-ReviewCarryOver $member.reviewedIdentity $prior $member.stackTree
        if (-not (Test-Ordinal $member.patchIdentity $proof.patchIdentity)) { throw "train member $($member.id) records a patch identity that is not its reviewed patch identity" }
        $changed = @(Get-ChangedPaths $member.reviewedIdentity.baseIdentity $member.reviewedIdentity.treeIdentity)
        if (@(Get-TrainSoloPaths $changed).Count) { throw "train member $($member.id) changes a solo path" }
        $memberProfile = (Read-Profiles).profiles.($member.profile)
        Assert-TrainProfile $member.profile $memberProfile
        Assert-ProfileCoversChanges $member.profile $memberProfile $changed $Receipt.baseIdentity
        Assert-ReviewUnchanged $member.review $member.profile $member.reviewedIdentity
        Assert-TruthEvidence ([ordered]@{ baseIdentity = $prior; treeIdentity = $member.stackTree }) $member.review $Receipt.results
        $prior = $member.stackCommit
    }
    if ($prior -cne $Receipt.stackTop -or (Invoke-HarnessGit @('rev-parse', "$($Receipt.stackTop)^{tree}")).Trim() -cne $Receipt.treeIdentity) { throw 'the train stack top is not the last member or not the combined tree' }
    Assert-ReceiptTestEvidence $Receipt.results
    Assert-ReceiptNumericPolicyEvidence $Receipt.profile $Receipt.results $Receipt.baseIdentity
    Write-Host "RECEIPT accepted: train of $($members.Count) member(s), one S3 of tree $($Receipt.treeIdentity)"
}

# Lands a train receipt from the train worktree: HEAD is exactly the stack top on
# the receipt base, which is origin/main; the receipt verifies; one atomic push
# moves every member's branch copy to its stack commit (a lease pinned to the copy
# the train checked) and fast-forwards main, all or nothing. A retry after an
# unconfirmed push goes through land -Receipt with the same receipt. Landed
# entries leave the queue.
function Invoke-TrainLand([string] $ReceiptPath) {
    $receipt = Read-Json $ReceiptPath
    if ((Get-CurrentBranch) -cne $script:TrainBranch -or (Invoke-HarnessGit @('rev-parse', 'HEAD')).Trim() -cne $receipt.stackTop -or -not (Test-CleanWorktree)) { throw "a train receipt lands from the clean train worktree on $($script:TrainBranch) at its stack top $($receipt.stackTop)" }
    Assert-PushPreconditions 'land'
    $remote = Update-OriginMain
    if ($remote -ceq $receipt.stackTop) { Write-Host "LANDED $remote (already remote)" }
    else {
        if ($remote -cne $receipt.baseIdentity) { throw "origin/main advanced to $remote since the train's S3 on $($receipt.baseIdentity); nothing landed; run train again (the queue is kept)" }
        Assert-PublishableTrainReceipt $receipt
        Assert-SameIdentity $receipt (Get-CandidateIdentity)
        # One atomic push: every branch copy by a lease pinned to the copy the train
        # checked (a creation lease when it had none) and main as a fast-forward. The
        # remote applies all of it or nothing. A copy already at its stack commit (a
        # retry) is left out.
        $leases = [Collections.Generic.List[string]]::new()
        $refspecs = [Collections.Generic.List[string]]::new()
        foreach ($member in @($receipt.members)) {
            # Explicit intent for a retry (git would also report such a ref up to date).
            if ((Get-RemoteTip "refs/heads/$($member.branch)") -ceq $member.stackCommit) { continue }
            $leases.Add("--force-with-lease=refs/heads/$($member.branch):$(if ($member.remoteCopy) { $member.remoteCopy } else { '' })")
            $refspecs.Add("$($member.stackCommit):refs/heads/$($member.branch)")
        }
        $refspecs.Add("$($receipt.stackTop):refs/heads/main")
        try { $null = Invoke-HarnessGit (@('push', '--atomic') + @($leases) + @('origin') + @($refspecs)) }
        catch {
            $reason = $_.Exception.Message
            $now = try { Get-RemoteTip 'refs/heads/main' } catch { $null }
            if ($now -ceq $receipt.baseIdentity) { throw "the atomic landing push was rejected and main is still at the receipt base, so nothing moved (a branch copy changed, or main advanced); reconcile and retry land -Receipt $ReceiptPath, or run train again. $reason" }
            throw "landing of train stack $($receipt.stackTop) is unconfirmed (main is at $(if ($now) { $now } else { 'an unknown commit' })). Retry land -Receipt $ReceiptPath from the train worktree; do not run train again before it reports LANDED or a rejection. $reason"
        }
        # The atomic push succeeded, so every branch copy moved with main; main confirms it.
        if ((Get-RemoteTip 'refs/heads/main') -cne $receipt.stackTop) {
            throw "landing of train stack $($receipt.stackTop) is unconfirmed. Retry land -Receipt $ReceiptPath from the train worktree after resolving the transport/remote condition."
        }
        Write-Host "LANDED train stack $($receipt.stackTop) on origin/main: $(@($receipt.members | ForEach-Object { $_.id }) -join ', ')"
    }
    foreach ($member in @($receipt.members)) {
        foreach ($item in @(Get-TrainQueue | Where-Object { $_.name -ceq $member.entry -and $_.entry.head -ceq $member.queuedHead })) { Remove-TrainEntry $item }
    }
}

# land -Receipt of a train receipt (a retry) holds the train lock and the S3 slot,
# like the train.
function Invoke-TrainLandRetry([string] $ReceiptPath) {
    $lock = Enter-TrainLock
    try {
        $slot = Enter-S3Slot 'train-land' $script:SlotWaitMinutes
        try { Invoke-TrainLand $ReceiptPath } finally { Exit-S3Slot $slot }
    }
    finally { $lock.Dispose() }
}

# ---- Self-test ----

# The merge train on the fixture repository (Test-HarnessState).
# - Enqueue refuses solo paths, a forged attestation, a profile that does not
#   build and test, an ineligible docs member and a duplicate.
# - A docs-only queue is refused; a held train lock refuses a second train
#   before it touches anything.
# - End to end, a docs member and two code members (one with two commits, each
#   code member promoting a capability, one with an earlier remote branch copy)
#   ride exactly one combined S3 under the slot after the grants; every commit
#   lands in queue order and each branch copy moves by lease.
# - Forged train receipts are refused (position tree, skipped, swapped or
#   unlisted member, patch identity, foreign reviewed tree, profile mix,
#   combined tree, main or duplicate branch, changed review, unmapped truth
#   claim, solo path, docs coverage, foreign remote copy); land routes a train
#   receipt only from the train worktree and never rebases it.
# - A member's unmapped truth claim and a red S3 each move neither main nor the
#   queue.
# - One train ejects a moved branch, a forged entry, an upstream collision, an
#   earlier-member collision, solo paths (two spellings), a changed snapshot, a
#   foreign tree, a merge commit, a profile that does not build and test, a
#   review-file collision, an attestation outside the snapshot, an escaping
#   snapshot path, a foreign remote copy and a docs path the published list no
#   longer admits, while the valid member lands and another profile waits.
# - origin/main advancing before the run or during the S3 refuses the landing.
function Test-TrainFixture([string] $Root, $TestStep) {
    $trainRoot = Join-Path (Get-GeneratedTempParent) ('buk-harness-train-' + [guid]::NewGuid().ToString('N'))
    $log = [Collections.Generic.List[string]]::new()
    $fail = ''
    $sideEffect = $null
    $beforeRun = $null
    $production = @{ runner = $script:ProfileRunner; gate = $script:TrainEntryGate; grants = $script:TrainGrants; continuation = $script:TrainContinuation; override = $script:TrainWorktreeOverride; solo = $script:TrainSoloPattern }
    # The production hand-off runs the train worktree's own harness from inside
    # that worktree (the one-root rule), never from the caller's directory.
    $handoff = New-GeneratedDirectory 'buk-harness-handoff-'
    try {
        $marker = Join-Path $handoff 'cwd.txt'
        New-Item -ItemType Directory -Path (Join-Path $handoff 'tools') | Out-Null
        [IO.File]::WriteAllText((Join-Path $handoff 'tools/buk.ps1'), "[IO.File]::WriteAllText('$($marker.Replace("'", "''"))', (Get-Location).ProviderPath + '|' + (`$args -join ' ')); exit 0")
        & $production.continuation $handoff
        if ([IO.File]::ReadAllText($marker) -cne "$handoff|train -WaitMinutes $($script:SlotWaitMinutes)") { throw "the train hand-off did not run in the train worktree: $([IO.File]::ReadAllText($marker))" }
    }
    finally { Remove-GeneratedDirectory $handoff 'buk-harness-handoff-*' }
    function Enable-ProcessTreeKillOnExit { $log.Add('bind') }
    $script:TrainWorktreeOverride = $trainRoot
    $script:TrainEntryGate = { param([bool] $DocsMember) $log.Add("gate:$DocsMember") }
    $script:TrainGrants = { param([string] $ProfileName, $ProfileData) $log.Add('grants'); [ordered]@{ scope = 'fixture'; passes = 0 } }
    $script:TrainContinuation = {
        param([string] $TrainRoot)
        $log.Add('continue')
        if ($beforeRun) { & $beforeRun }
        $saved = $script:RepositoryRoot; $script:RepositoryRoot = $TrainRoot
        try { $null = Invoke-Train } finally { $script:RepositoryRoot = $saved }
    }
    $script:ProfileRunner = @{
        run = {
            param($step, $profileName, $mode)
            $directory = Get-S3SlotDirectory
            $probe = Open-S3SlotHandle $directory
            if ($null -ne $probe) { $probe.Dispose(); throw "train step $step ran without the S3 slot" }
            if ((Read-S3SlotHolder $directory).pid -ne $PID) { throw "the S3 slot is not held by the train during $step" }
            $log.Add($step)
            if ($step -ceq $fail) { throw "fixture $step failed" }
            if ($sideEffect) { & $sideEffect $step }
            if ($step -cne 'tests') { return [ordered]@{ step = $step; result = 'passed'; commands = @(); tests = @(); numericPolicy = @() } }
            # The suite of the train worktree names that worktree's test assembly.
            $reports = @(foreach ($report in @($TestStep.tests | ForEach-Object { $_.reports })) {
                $destination = Join-Path $script:RepositoryRoot $report.path
                New-Item -ItemType Directory -Force -Path (Split-Path -Parent $destination) | Out-Null
                [IO.File]::WriteAllText($destination, [IO.File]::ReadAllText((Join-Path $Root $report.path)).Replace($TestStep.tests[0].assembly.ToLowerInvariant(), (Get-TestAssemblyPath).ToLowerInvariant()))
                $destination
            })
            [ordered]@{ step = 'tests'; result = 'passed'; commands = @(); tests = @(Read-TestEvidence $reports $TestStep.tests[0].filter (Get-TestAssemblyPath)); numericPolicy = @() }
        }
        start = { throw 'the train fixture profile has no concurrent steps' }; complete = { throw 'unexpected' }; stop = { }
    }
    $inTrain = { param([scriptblock] $Action) $saved = $script:RepositoryRoot; $script:RepositoryRoot = $trainRoot; try { & $Action } finally { $script:RepositoryRoot = $saved } }
    $resetMain = { $null = Invoke-HarnessGit @('checkout', '--quiet', '--force', 'main'); $null = Invoke-HarnessGit @('reset', '--hard', '--quiet', (Update-OriginMain)); $null = Invoke-HarnessGit @('clean', '-fdq') }
    # A reviewed fixture slice branch: one commit per file set; -Claims maps every
    # truth claim of the slice to the fixture's passing test. Returns the review path.
    $slice = {
        param([string] $Name, [hashtable[]] $Commits, [string] $ProfileName = 'train-fixture', [string] $ReviewName = '', [switch] $Claims)
        & $resetMain
        $null = Invoke-HarnessGit @('checkout', '--quiet', '-B', "slice/$Name")
        $index = 0
        foreach ($files in $Commits) {
            $index++
            foreach ($file in $files.GetEnumerator()) { $null = Set-FixtureFile $file.Key $file.Value }
            $null = Invoke-HarnessGit @('add', '--all'); $null = Invoke-HarnessGit @('commit', '--quiet', '-m', "$Name commit $index")
        }
        $identity = Get-CandidateIdentity -Fetch
        $review = Write-FixtureReview $identity (Get-ReviewTier @(Get-ChangedPaths $identity.baseIdentity $identity.treeIdentity)) -PreReview -Name $(if ($ReviewName) { $ReviewName } else { "train-$Name" })
        $mapped = if ($Claims) { @(Get-TruthClaims $identity | ForEach-Object { $_.tests = @('fixture.passes'); $_ }) } else { @() }
        Edit-FixtureJson $review { param($r) $r.profile = $ProfileName; $r | Add-Member -NotePropertyName evidenceClaims -NotePropertyValue $mapped -Force }
        return $review
    }
    $enqueue = {
        param([string] $Name, [hashtable[]] $Commits, [string] $ProfileName = 'train-fixture', [string] $ReviewName = '', [switch] $Claims)
        $review = & $slice $Name $Commits $ProfileName $ReviewName -Claims:$Claims
        $null = Invoke-TrainEnqueue $review $ProfileName
        & $resetMain
    }
    $entryOf = { param([string] $Id) @(Get-TrainQueue | Where-Object { $_.entry.id -ceq $Id })[0] }
    $advance = {
        param([hashtable] $Files)
        $tip = Update-OriginMain
        $commit = New-FixtureCommit (New-FixtureTree "$tip^{tree}" $Files) $tip 'Upstream train fixture'
        $null = Invoke-HarnessGit @('push', 'origin', "${commit}:refs/heads/main")
        return Update-OriginMain
    }
    $capability = { param([string] $Id) "{`"capabilities`":[{`"id`":`"$Id`",`"state`":`"validated`",`"evidence`":[`"$Id.native`"]}]}" }
    $latestReceipt = { @(Get-ChildItem -LiteralPath (Join-Path $trainRoot '.buk/receipts/train') -Filter '*.json' | Sort-Object LastWriteTimeUtc)[-1].FullName }
    try {
        # The fixture's full profile (release-build and tests, run by the fake runner) is published first.
        & $resetMain
        Edit-FixtureJson (Join-Path $Root 'development/agent-workflow-profiles.json') { param($p) $p.profiles | Add-Member -NotePropertyName 'train-fixture' -NotePropertyValue ([pscustomobject]@{ rootSteps = @('release-build', 'tests') }) }
        $null = Invoke-HarnessGit @('commit', '--quiet', '-am', 'Train fixture profile'); $null = Invoke-HarnessGit @('push', 'origin', 'HEAD:refs/heads/main')

        # Enqueue refusals.
        $review = & $slice 'solo' @(@{ 'tools/x.ps1' = 'exit 0' })
        Assert-HarnessRejects 'enqueue solo path' 'lands solo (it changes tools/x.ps1)' { Invoke-TrainEnqueue $review 'train-fixture' }
        $review = & $slice 'forged' @(@{ 'forged/a.txt' = 'a' })
        Edit-FixtureJson $review { param($r) $r.treeIdentity = '0' * 40 }
        Assert-HarnessRejects 'enqueue forged attestation' 'settled identity changed' { Invoke-TrainEnqueue $review 'train-fixture' }
        $review = & $slice 'weak' @(@{ 'weak/a.txt' = 'a' }) 'foundation'
        Assert-HarnessRejects 'enqueue a profile without build and tests' 'does not build and test' { Invoke-TrainEnqueue $review 'foundation' }
        $review = & $slice 'badocs' @(@{ 'notes/a.txt' = 'a' }) 'docs'
        Assert-HarnessRejects 'enqueue ineligible docs member' 'not eligible: notes/a.txt' { Invoke-TrainEnqueue $review 'docs' }
        $review = & $slice 'tz' @(@{ 'tz/a.txt' = 'a' })
        $foreignCopy = New-FixtureCommit (New-FixtureTree 'refs/remotes/origin/main^{tree}' @{ 'tz/other.txt' = 'another writer' }) (Update-OriginMain) 'Another writer'
        $null = Invoke-HarnessGit @('push', 'origin', "${foreignCopy}:refs/heads/slice/tz")
        Assert-HarnessRejects 'enqueue over a foreign remote copy' 'is not an earlier version of the queued head' { Invoke-TrainEnqueue $review 'train-fixture' }
        & {
            function Invoke-Grants([string] $Manifest) { $log.Add("grant:$Manifest"); 1 }
            $granted = & $production.grants 'strict' ([pscustomobject]@{ rootSteps = @('release-build', 'tests', 'numeric-policy') })
            $skipped = & $production.grants 'plain' ([pscustomobject]@{ rootSteps = @('release-build', 'tests') })
            if ($granted.scope -cne 'lib' -or $granted.passes -ne 1 -or $null -ne $skipped -or ($log -join ',') -cne 'grant:') { throw "the train grants do not follow the profile's numeric-policy step: $($log -join ',')" }
        }
        $log.Clear()
        $review = & $slice 'td' @(@{ 'roadmap/td.md' = '# Docs member' }) 'docs'
        $null = Invoke-TrainEnqueue $review 'docs'
        Assert-HarnessRejects 'enqueue twice' 'already queued' { Invoke-TrainEnqueue $review 'docs' }
        & $resetMain
        if (($log -join ',') -cne 'gate:True') { throw "the entry gate ran for a refused member or not for the docs member: $($log -join ',')" }
        Assert-HarnessRejects 'docs-only train' 'holds no code member with a full profile' { Invoke-Train }
        if ((Get-RemoteTip 'refs/heads/main') -cne (Update-OriginMain) -or @(Get-TrainQueue).Count -ne 1) { throw 'a refused docs-only train changed main or the queue' }

        # A held train lock refuses a second train before it prepares anything.
        $marker = Join-Path $trainRoot 'running-train-marker.txt'
        [IO.File]::WriteAllText($marker, 'a running train owns this worktree')
        $held = Enter-TrainLock
        try {
            if (-not (Test-TrainRunning)) { throw 'a held train lock is not reported as a running train' }
            $log.Clear()
            Assert-HarnessRejects 'train under a running train' 'a train is running' { Invoke-Train }
            if ($log.Count -or -not (Test-Path -LiteralPath $marker)) { throw "a train under a running train bound or prepared something: $($log -join ',')" }
            $warnings = @(Invoke-TrainLeave 'td' 3>&1 | Where-Object { $_ -is [Management.Automation.WarningRecord] })
            if (-not $warnings.Count -or "$($warnings[0])" -notlike 'a train is running*') { throw 'train-leave did not warn about the running train' }
            $review = & $slice 'td' @(@{ 'roadmap/td.md' = '# Docs member' }) 'docs'
            $null = Invoke-TrainEnqueue $review 'docs'
            & $resetMain
        }
        finally { $held.Dispose() }
        Remove-Item -LiteralPath $marker
        Assert-HarnessRejects 'train typed inside the train worktree' 'runs only the train its outer process started' { & $inTrain { Invoke-Train } }
        # With a live outer train (lock and owner token held), an inner train needs the token.
        $held = Enter-TrainLock
        $ownerPath = Join-Path (Get-TrainDirectory) 'train.owner'
        try {
            [IO.File]::WriteAllText($ownerPath, 'live-outer-token')
            Assert-HarnessRejects 'inner train without the token' 'runs only the train its outer process started' { & $inTrain { Invoke-Train } }
            $env:BUK_TRAIN_TOKEN = 'another-token'
            Assert-HarnessRejects 'inner train with another token' 'runs only the train its outer process started' { & $inTrain { Invoke-Train } }
        }
        finally { Remove-Item Env:BUK_TRAIN_TOKEN -ErrorAction SilentlyContinue; Remove-Item -LiteralPath $ownerPath -Force -ErrorAction SilentlyContinue; $held.Dispose() }
        $log.Clear()

        # End to end: the docs member and two code members ride one combined S3.
        $review = & $slice 'ta' @(@{ 'ta/a.txt' = 'a'; 'status/language-capabilities.json' = (& $capability 'fixture-ta') }, @{ 'ta/b.txt' = 'b' }) -Claims
        $null = Invoke-HarnessGit @('push', 'origin', 'slice/ta~1:refs/heads/slice/ta')
        $null = Invoke-TrainEnqueue $review 'train-fixture'
        $review = & $slice 'tb' @(@{ 'tb/c.txt' = 'c'; 'status/stdlib-capabilities.json' = (& $capability 'fixture-tb') }) -Claims
        $null = Invoke-HarnessGit @('push', 'origin', 'slice/tb:refs/heads/slice/tb')
        $null = Invoke-TrainEnqueue $review 'train-fixture'
        & $resetMain
        $base = Update-OriginMain
        $log.Clear()
        Invoke-Train
        $landed = Update-OriginMain
        $subjects = @((Invoke-HarnessGit @('log', '--format=%s', '--reverse', "$base..$landed")).Split("`n", [StringSplitOptions]::RemoveEmptyEntries) | ForEach-Object { $_.Trim() })
        if (($log -join ',') -cne 'bind,continue,bind,grants,release-build,tests') { throw "the train did not bind first and run exactly one combined S3 after the grants: $($log -join ',')" }
        if ((Test-Path -LiteralPath (Join-Path (Get-TrainDirectory) 'train.owner')) -or $env:BUK_TRAIN_TOKEN) { throw 'the finished train left its owner token behind' }
        if (($subjects -join '|') -cne 'td commit 1|ta commit 1|ta commit 2|tb commit 1') { throw "the train did not preserve every member commit in queue order: $($subjects -join '|')" }
        $receiptPath = & $latestReceipt
        $receipt = Read-Json $receiptPath
        if ($receipt.stackTop -cne $landed -or @($receipt.members).Count -ne 3 -or @(Get-TrainQueue).Count -or $receipt.grants.scope -cne 'fixture' -or
            (Get-RemoteTip 'refs/heads/slice/ta') -cne $receipt.members[1].stackCommit -or (Get-RemoteTip 'refs/heads/slice/tb') -cne $landed -or -not $receipt.members[1].remoteCopy -or
            $receipt.metrics.fullRuns -ne 1 -or $receipt.metrics.members -ne 3) { throw 'the train receipt, branch copies or queue do not match the landed stack' }

        # Forged train receipts are refused.
        $forged = Join-Path $trainRoot '.buk/train-forged.json'
        foreach ($case in @(
            @{ name = 'position tree'; expected = 'records a tree that is not its stack position'; edit = { param($r) $r.members[1].stackTree = $r.members[0].stackTree } },
            @{ name = 'skipped member listed'; expected = 'lists commits that are not exactly its range'; edit = { param($r) $r.members[1].stackCommit = $r.members[1].stackBase; $r.members[1].commits = @() } },
            @{ name = 'unlisted member'; expected = 'does not sit on the member below it'; edit = { param($r) $r.members = @($r.members[0], $r.members[2]); $r.members[1].position = 2 } },
            @{ name = 'swapped members'; expected = 'is not at position'; edit = { param($r) $r.members = @($r.members[1], $r.members[0], $r.members[2]) } },
            @{ name = 'forged patch identity'; expected = 'records a patch identity that is not'; edit = { param($r) $r.members[2].patchIdentity = 'a' * 64 } },
            @{ name = 'foreign reviewed tree'; expected = 'review carry-over refused'; edit = { param($r) $r.members[2].reviewedIdentity.treeIdentity = $r.members[1].reviewedIdentity.treeIdentity; $r.members[2].queuedHead = $r.members[1].queuedHead; $r.members[2].remoteCopy = $null } },
            @{ name = 'profile mix'; expected = 'declares profile stdlib-core'; edit = { param($r) $r.members[1].profile = 'stdlib-core' } },
            @{ name = 'code member declared docs'; expected = 'not eligible: status/language-capabilities.json'; edit = { param($r) $r.members[1].profile = 'docs' } },
            @{ name = 'combined tree'; expected = 'not the combined tree'; edit = { param($r) $r.treeIdentity = $r.members[0].stackTree } },
            @{ name = 'member branch main'; expected = "'main' is not a slice branch"; edit = { param($r) $r.members[0].branch = 'main' } },
            @{ name = 'duplicate member branch'; expected = 'a branch appears twice'; edit = { param($r) $r.members[2].branch = $r.members[1].branch.ToUpperInvariant() } },
            @{ name = 'foreign remote copy'; expected = 'records a remote copy that is not an earlier version'; edit = { param($r) $r.members[1].remoteCopy = $r.members[2].stackCommit } },
            @{ name = 'queued head moved onto the remote copy'; expected = 'records a queued head that is not its reviewed tree'; edit = { param($r) $r.members[1].queuedHead = $r.members[1].remoteCopy } },
            @{ name = 'unexecuted truth claim'; expected = 'exact passing S3 test names'; edit = { param($r) foreach ($test in @($r.results[1].tests)) { foreach ($report in @($test.reports)) { $report.passedTests = @() } } } }
        )) {
            Copy-Item -LiteralPath $receiptPath -Destination $forged -Force
            Edit-FixtureJson $forged $case.edit
            Assert-HarnessRejects "train receipt $($case.name)" $case.expected { & $inTrain { Assert-PublishableTrainReceipt (Read-Json $forged) } }
        }
        $script:TrainSoloPattern = '^ta/'
        try { Assert-HarnessRejects 'train receipt solo member' 'changes a solo path' { & $inTrain { Assert-PublishableTrainReceipt $receipt } } }
        finally { $script:TrainSoloPattern = $production.solo }
        $reportPath = Join-Path $trainRoot $receipt.members[1].review.reports[0].report
        $reportBytes = [IO.File]::ReadAllBytes($reportPath)
        [IO.File]::AppendAllText($reportPath, 'tampered')
        Assert-HarnessRejects 'train receipt changed review' 'changed since admission' { & $inTrain { Assert-PublishableTrainReceipt $receipt } }
        [IO.File]::WriteAllBytes($reportPath, $reportBytes)
        & $inTrain { Assert-PublishableTrainReceipt $receipt }
        # land routes a train receipt: never rebased, only from the train worktree.
        Assert-HarnessRejects 'train receipt rebased' 'cannot be rebased' { Invoke-Land $receiptPath -Rebase }
        Assert-HarnessRejects 'train receipt outside the train worktree' 'lands from the clean train worktree' { Invoke-Land $receiptPath }
        & $inTrain { Invoke-Land $receiptPath }

        # An unmapped truth claim of a member refuses the train after its S3.
        & $enqueue 'tj' @(@{ 'status/language-capabilities.json' = (& $capability 'fixture-tj') })
        $tip = Update-OriginMain
        $receipts = @(Get-ChildItem -LiteralPath (Join-Path $trainRoot '.buk/receipts/train') -Filter '*.json').Count
        Assert-HarnessRejects 'train with an unmapped truth claim' 'exact passing S3 test names' { Invoke-Train }
        if ((Get-RemoteTip 'refs/heads/main') -cne $tip -or @(Get-TrainQueue).Count -ne 1 -or @(Get-ChildItem -LiteralPath (Join-Path $trainRoot '.buk/receipts/train') -Filter '*.json').Count -ne $receipts) { throw 'a train with an unmapped truth claim moved main or the queue, or wrote a receipt' }
        Invoke-TrainLeave 'tj'

        # A red S3 moves neither main nor the queue.
        & $enqueue 'tc' @(@{ 'tc/a.txt' = 'a' })
        & $enqueue 'te' @(@{ 'te/a.txt' = 'a' })
        $tip = Update-OriginMain
        $log.Clear(); $fail = 'tests'
        Assert-HarnessRejects 'red train' 'fixture tests failed' { Invoke-Train }
        $fail = ''
        if ((Get-RemoteTip 'refs/heads/main') -cne $tip -or @(Get-TrainQueue).Count -ne 2 -or (Get-RemoteTip 'refs/heads/slice/tc') -or ($log -join ',') -cne 'bind,continue,bind,grants,release-build,tests') { throw 'a red train moved main, a branch copy or the queue' }

        # One train ejects every member that fails an entry proof; the valid member
        # lands and a member of another profile waits for its own train.
        $null = Invoke-HarnessGit @('checkout', '--quiet', 'slice/tc'); $null = Set-FixtureFile 'tc/b.txt' 'moved'
        $null = Invoke-HarnessGit @('add', '--all'); $null = Invoke-HarnessGit @('commit', '--quiet', '-m', 'tc moved after entry'); & $resetMain
        Edit-FixtureJson (& $entryOf 'te').path { param($e) $e.patchIdentity = 'b' * 64 }
        & $enqueue 'tf' @(@{ 'tf/a.txt' = 'slice' })
        & $enqueue 'tl1' @(@{ 'tl/shared.txt' = 'first' })
        & $enqueue 'tl2' @(@{ 'tl/shared.txt' = 'second' })
        $script:TrainSoloPattern = '(?!)'
        try {
            & $enqueue 'tm' @(@{ 'tools/x.ps1' = 'exit 0' })
            & $enqueue 'tn' @(@{ 'sub/directory.build.props' = '<Project />' })
        }
        finally { $script:TrainSoloPattern = $production.solo }
        & $enqueue 'to' @(@{ 'to/a.txt' = 'a' })
        $toEntry = & $entryOf 'to'
        [IO.File]::AppendAllText((Join-Path $toEntry.files $toEntry.entry.attestation), ' ')
        & $enqueue 'tp' @(@{ 'tp/a.txt' = 'a' })
        Edit-FixtureJson (& $entryOf 'tp').path { param($e) $e.treeIdentity = (Invoke-HarnessGit @('rev-parse', 'refs/remotes/origin/main^{tree}')).Trim() }
        $review = & $slice 'tq' @(@{ 'tq/a.txt' = 'a' })
        $null = Invoke-HarnessGit @('checkout', '--quiet', '-b', 'tq-side', 'refs/remotes/origin/main'); $null = Set-FixtureFile 'tq/side.txt' 'side'
        $null = Invoke-HarnessGit @('add', '--all'); $null = Invoke-HarnessGit @('commit', '--quiet', '-m', 'tq side')
        $null = Invoke-HarnessGit @('checkout', '--quiet', 'slice/tq'); $null = Invoke-HarnessGit @('merge', '--quiet', '--no-ff', '-m', 'tq merge', 'tq-side')
        $identity = Get-CandidateIdentity -Fetch
        $review = Write-FixtureReview $identity (Get-ReviewTier @(Get-ChangedPaths $identity.baseIdentity $identity.treeIdentity)) -PreReview -Name 'train-tq'
        Edit-FixtureJson $review { param($r) $r.profile = 'train-fixture' }
        & { function Assert-LinearSliceHistory { }; $null = Invoke-TrainEnqueue $review 'train-fixture' }
        & $resetMain
        & $enqueue 'tr' @(@{ 'tr/a.txt' = 'a' })
        Edit-FixtureJson (& $entryOf 'tr').path { param($e) $e.profile = 'foundation' }
        & $enqueue 'ts1' @(@{ 'ts1/a.txt' = 'a' }) -ReviewName 'train-shared'
        & $enqueue 'ts2' @(@{ 'ts2/a.txt' = 'a' }) -ReviewName 'train-shared'
        & $enqueue 'tt' @(@{ 'tt/a.txt' = 'a' })
        Edit-FixtureJson (& $entryOf 'tt').path { param($e) $e.attestation = '.buk/reviews/train-tt/absent.json' }
        & $enqueue 'tu' @(@{ 'tu/a.txt' = 'a' })
        Edit-FixtureJson (& $entryOf 'tu').path { param($e) $e.files[0].path = '.buk/reviews/../../escape.json' }
        & $enqueue 'tv' @(@{ 'tv/a.txt' = 'a' })
        $foreign = New-FixtureCommit (New-FixtureTree 'refs/remotes/origin/main^{tree}' @{ 'tv/other.txt' = 'another writer' }) (Update-OriginMain) 'Another writer'
        $null = Invoke-HarnessGit @('push', 'origin', "${foreign}:refs/heads/slice/tv")
        & $enqueue 'tx' @(@{ 'tx/a.txt' = 'a' })
        Edit-FixtureJson (& $entryOf 'tx').path { param($e) $e.baseIdentity = $foreign }
        & $enqueue 'tw' @(@{ 'roadmap/tw.md' = '# Docs member' }) 'docs'
        & $enqueue 'tg' @(@{ 'tg/a.txt' = 'g' })
        & $enqueue 'th' @(@{ 'th/a.txt' = 'h' }) 'stdlib-core'
        $policy = (Invoke-HarnessGit @('show', 'refs/remotes/origin/main:development/validation-policy.md')).Replace("``````buk-docs-paths`n", "``````buk-docs-paths`n- ^roadmap/tw\.md$`n")
        $null = & $advance @{ 'tf/a.txt' = 'upstream'; 'development/validation-policy.md' = $policy }
        $log.Clear()
        Invoke-Train
        $receipt = Read-Json (& $latestReceipt)
        $reasons = @{}
        foreach ($ejection in @($receipt.ejections)) { $reasons[$ejection.id] = $ejection.reason }
        $expected = [ordered]@{
            tc = 'moved after entry'; te = 'patch identity does not match'; tf = 'changed slice paths (tf/a.txt)'; tl2 = 'changed slice paths (tl/shared.txt)'
            tm = 'lands solo (tools/x.ps1)'; tn = 'lands solo (sub/directory.build.props)'; to = 'review snapshot changed'; tp = 'queued tree is not the tree'
            tq = 'merge commit'; tr = 'does not build and test'; ts2 = 'collides with an earlier member'; tt = 'not part of the review snapshot'
            tu = 'not a path under .buk/reviews/'; tv = 'is not an earlier version of the queued head'; tx = 'queued base is not an ancestor'; tw = 'not eligible: roadmap/tw.md'
        }
        foreach ($id in $expected.Keys) { if (-not $reasons.ContainsKey($id) -or $reasons[$id] -notlike "*$($expected[$id])*") { throw "the train did not eject $id for '$($expected[$id])': $($reasons[$id])" } }
        if ((@($receipt.members | ForEach-Object { $_.id }) -join ',') -cne 'tl1,ts1,tg' -or $reasons.Count -ne $expected.Count -or (Get-RemoteTip 'refs/heads/main') -cne $receipt.stackTop -or
            (Test-Path -LiteralPath (Join-Path $trainRoot 'escape.json')) -or (@(Get-TrainQueue | ForEach-Object { $_.entry.id }) -join ',') -cne 'th') { throw 'the ejecting train did not land exactly the valid members' }
        Invoke-TrainLeave 'th'

        # A branch copy that moved during the S3 refuses the atomic landing: nothing
        # moves. Once reconciled, a retry holding the train lock lands the same stack
        # and skips a copy an earlier attempt already moved.
        $review = & $slice 'ua' @(@{ 'ua/a.txt' = 'a' })
        $uaHead = (Invoke-HarnessGit @('rev-parse', 'slice/ua')).Trim()
        $null = Invoke-HarnessGit @('push', 'origin', 'slice/ua:refs/heads/slice/ua')
        $null = Invoke-TrainEnqueue $review 'train-fixture'
        & $enqueue 'ub' @(@{ 'ub/a.txt' = 'b' })
        $tip = Update-OriginMain
        $moved = New-FixtureCommit (New-FixtureTree "$uaHead^{tree}" @{ 'ua/later.txt' = 'newer work' }) $uaHead 'Newer work on ua'
        $sideEffect = { param($step) if ($step -ceq 'tests') { $saved = $script:RepositoryRoot; $script:RepositoryRoot = $Root; try { $null = Invoke-HarnessGit @('push', 'origin', "${moved}:refs/heads/slice/ua") } finally { $script:RepositoryRoot = $saved } } }
        Assert-HarnessRejects 'train over a branch copy that moved' 'atomic landing push was rejected' { Invoke-Train }
        $sideEffect = $null
        if ((Get-RemoteTip 'refs/heads/main') -cne $tip -or (Get-RemoteTip 'refs/heads/slice/ua') -cne $moved -or (Get-RemoteTip 'refs/heads/slice/ub') -or @(Get-TrainQueue).Count -ne 2) { throw 'a refused atomic landing moved main or a branch copy, lost the newer push or dropped the queue' }
        $leased = & $latestReceipt
        $null = Invoke-HarnessGit @('push', '--force', 'origin', "${uaHead}:refs/heads/slice/ua")
        $null = Invoke-HarnessGit @('push', 'origin', "$((Read-Json $leased).members[1].stackCommit):refs/heads/slice/ub")
        $held = Enter-TrainLock
        try { Assert-HarnessRejects 'land retry under a running train' 'a train is running' { & $inTrain { Invoke-Land $leased } } }
        finally { $held.Dispose() }
        & $inTrain { Invoke-Land $leased }
        if ((Get-RemoteTip 'refs/heads/main') -cne (Read-Json $leased).stackTop -or (Get-RemoteTip 'refs/heads/slice/ua') -cne (Read-Json $leased).members[0].stackCommit -or @(Get-TrainQueue).Count) { throw 'the train land retry did not land the stack and dequeue it' }

        # origin/main advancing before the run or during the S3 refuses the landing and keeps the queue.
        & $enqueue 'ti' @(@{ 'ti/a.txt' = 'i' })
        $beforeRun = { $saved = $script:RepositoryRoot; $script:RepositoryRoot = $Root; try { $null = & $advance @{ 'roadmap/moved.md' = '# Moved' } } finally { $script:RepositoryRoot = $saved } }
        Assert-HarnessRejects 'train after origin/main moved' 'after the train worktree was prepared' { Invoke-Train }
        $beforeRun = $null
        $sideEffect = { param($step) if ($step -ceq 'tests') { $saved = $script:RepositoryRoot; $script:RepositoryRoot = $Root; try { $null = & $advance @{ 'roadmap/raced.md' = '# Raced' } } finally { $script:RepositoryRoot = $saved } } }
        Assert-HarnessRejects 'train over an advanced origin/main' 'origin/main advanced to' { Invoke-Train }
        $sideEffect = $null
        if (@(Get-TrainQueue).Count -ne 1 -or (Get-RemoteTip 'refs/heads/slice/ti')) { throw 'a refused train landing changed the queue or a branch copy' }
        Invoke-TrainLeave 'ti'
    }
    finally {
        $script:ProfileRunner = $production.runner; $script:TrainEntryGate = $production.gate; $script:TrainGrants = $production.grants
        $script:TrainContinuation = $production.continuation; $script:TrainWorktreeOverride = $production.override; $script:TrainSoloPattern = $production.solo
        foreach ($item in @(Get-TrainQueue)) { Remove-TrainEntry $item }
        foreach ($slot in @($script:S3Slots.Values)) { Exit-S3Slot $slot }
        try { $null = Invoke-HarnessGit @('worktree', 'remove', '--force', $trainRoot) } catch { }
        if (Test-Path -LiteralPath $trainRoot) { Remove-GeneratedDirectory $trainRoot 'buk-harness-train-*' }
        & $resetMain
    }
}
