---
title: "保存と読み込みの基本"
---

初めての方は [インストール](https://github.com/IShix-g/Saven#インストール) と [そのまま動かせる例](https://github.com/IShix-g/Saven#クイックスタート) から始めてください。

ここではゲームの進行と音量を別々に保存します。

[読み込み後の準備](#読み込み後にモデルを準備する) · [保存方法](#保存の使い方) · [復旧待ちの確認](#セーブが壊れていたとき) · [非同期初期化](#どちらを使うか) · [初期化の完了を待つ](#初期化の完了を待つ)

- [シーンが 1 つのゲームで復旧ダイアログを使いたい場合](#シーンが-1-つのゲームで復旧ダイアログを使いたい場合)
- [起動シーンで復旧を待つ](#起動シーンで復旧を待つ)
  - [Editor でゲームシーンから直接 Play する](#editor-でゲームシーンから直接-play-する)

## 流れ

[クイックスタート](https://github.com/IShix-g/Saven#クイックスタート) の `PlayerProgress` に加えて、設定用のクラスを用意します。

```csharp
[System.Serializable]
public sealed class GameSettings
{
    public float Volume;
}
```

起動時に Unity のメインスレッドで、すべての型を登録してから一度だけ初期化します。クイックスタートの `Start()` を、次のメソッドに丸ごと置き換えてください。

```csharp
void Start()
{
    SavenManager.Register<PlayerProgress>("progress.dat");
    SavenManager.Register<GameSettings>("settings.dat", () => new GameSettings { Volume = 0.8f });
    SavenManager.Initialize();

    if (SavenManager.HasPendingLoadRecovery)
    {
        Debug.LogWarning("セーブの復旧待ちです");
        return;
    }

    var progress = SavenManager.Get<PlayerProgress>();
    var settings = SavenManager.Get<GameSettings>();
    Debug.Log($"Level {progress.Level}, 音量 {settings.Volume}");

    progress.Level++;
    settings.Volume = 0.5f;
    SavenManager.SaveAll();
}
```

初回は音量が `0.8`、保存完了後の次の起動では `0.5` になります。`Get<T>()` はメモリ上のモデルを返します。`SaveAll()` は進行と音量をまとめて保存し、完了を待たずに次の処理へ進みます。

- セーブがなければ既定のモデルを作ります。音量のように初期値を指定するには、`Register` に生成関数を渡します。
- 既定の保存先は `Application.persistentDataPath/Saven/<ファイル名>` です。同じ型は 1 回だけ登録し、型ごとに別のファイル名を使います。シーンを開き直すたびに再登録しないよう、登録処理は起動時の 1 か所にまとめます。
- 復旧待ちのときは [読み込みエラーを確認](#セーブが壊れていたとき) してください。リセット・復旧・クラウド復元でモデルが差し替わったら、`Get<T>()` で取得し直します。

## 読み込み後にモデルを準備する

読み込んだモデルを使う前に整えたい場合は、モデルに `ISavenInitialize` を実装します。`OnSavenInitialize()` は、Saven がモデルを読み込んだり作ったりした後、`Get<T>()` などで取得できるようになる前に呼ばれます。

主な用途は、`null` になったフィールドを補うことです。フィールドに初期化子（`= new()`）を書いていても、読み込んだ後に `null` になることがあります。たとえば、後から追加したフィールドを古いセーブから読んだとき（シリアライザによる）や、保存データに `null` が入っていたときです。保存しないフィールドを、読み込んだ値から組み立て直すのにも使えます。

```csharp
using System.Collections.Generic;
using Saven;

[System.Serializable]
public sealed class Inventory : ISavenInitialize
{
    public List<string> ItemIds = new();

    [System.NonSerialized] HashSet<string> _owned;

    public void OnSavenInitialize()
    {
        // 初期化子があっても、読み込んだ結果が null のことがある
        ItemIds ??= new List<string>();
        _owned = new HashSet<string>(ItemIds);
    }

    public bool Has(string id) => _owned.Contains(id);

    public void Add(string id)
    {
        if (_owned.Add(id))
            ItemIds.Add(id);
    }
}
```

新しいモデルを用意するたびに 1 回呼ばれます。保存のときや、`Get<T>()` を呼ぶたびには呼ばれません。

| 呼ばれる場面 | 対象のモデル |
| --- | --- |
| 初期化 | 読み込んだモデル。セーブがないときや、自動復旧できずに復旧待ちになったときは初期データ |
| [Importer](../importer/) での取り込み | 旧データから取り込んだモデル |
| 復旧の「もう一度読み込む」「はじめから遊ぶ」 | 読み込み直したモデル、または新しい初期データ |
| [クラウドからの復元](../cloud-save/#同期状態の確認と復元) | 復元するモデル |
| `ResetAsync<T>()` | 新しい初期データ |

- Unity のメインスレッドで呼ばれます。**Allow Worker Deserialization** でワーカースレッドを使って読み込む場合も同じです。
- 対象は `SavenManager` と `SavenService` に登録したモデルです。[低レベル API](../advanced-api/) の `SaveSession<T>` を直接使う場合は呼ばれません。

**`OnSavenInitialize()` では例外を投げず、不正な値は補正してください。** 例外が出ると、Saven はそのモデルを公開せず、保存もしません。

- 初期化中なら、`Initialize()` / `InitializeAsync()` が失敗します。もう一度初期化すると読み込みからやり直しますが、同じセーブでは同じ例外が出るため、ゲームを始められなくなります。
- Importer で取り込んだモデルなら、取り込みの失敗として扱われ、復旧待ちになります。
- 復旧・クラウドからの復元・リセットの途中なら、その操作が失敗し、モデルは差し替わりません。リセットではセーブファイルを削除せず、クラウドからの復元では受け取ったデータを保存しません。

## まとめて保存する

| API | 動作 |
| --- | --- |
| `Save<T>()` | 1 つのモデルを保存（完了を待たない） |
| `SaveAll()` | 登録済みのモデルをまとめて保存（完了を待たない） |
| `SaveAsync<T>()` / `SaveAllAsync()` | 上と同じ保存を、`await` で完了まで待てる形で行う |
| `BeforeSaveAll` | 一括保存の直前に 1 回呼ばれるイベント。ゲーム状態をモデルに書き戻すのに使います |
| `SaveCompleted` | 保存が終わったときのイベント。成功なら `true` |

一括保存は、すべてのモデルの準備が終わってから書き込みます。準備中にエラーが起きると、その回は何も書き込みません。

## 保存の使い方

### 基本は Save で保存する

ふだんの保存は `Save<T>()` を、全モデルをまとめて保存するには `SaveAll()` を使います。DI で受け取った `SavenService` でも同じように呼べます。

```csharp
SavenManager.Save<PlayerProgress>(); // 進行だけを保存
```

- 完了を待たずに戻ります。呼び出しから戻った時点で、書き込みが終わっているとは限りません。
- 失敗は `Debug.LogException` に記録されます。結果は `SaveCompleted` イベントでも受け取れます。次の例を `MonoBehaviour` のメソッドとして追加します。

```csharp
void OnEnable() => SavenManager.SaveCompleted += OnSaved;
void OnDisable() => SavenManager.SaveCompleted -= OnSaved;

void OnSaved(System.Type type, bool succeeded)
{
    if (!succeeded)
        Debug.LogWarning($"{type.Name} を保存できませんでした");
}
```

### SaveAsync で完了を待つ

次のような場面では、`SaveAsync<T>()` / `SaveAllAsync()` を `await` してください。

- 保存してからシーン遷移やアプリ終了をするなど、順番が大事なとき
- 失敗したときに、ゲーム側で何かしたいとき

```csharp
await SavenManager.SaveAsync<PlayerProgress>();
UnityEngine.SceneManagement.SceneManager.LoadScene("Title"); // 保存が終わってから遷移する
```

失敗は `await` で例外として返ります。

```csharp
try
{
    await SavenManager.SaveAsync<PlayerProgress>();
}
catch (System.Exception error)
{
    Debug.LogException(error);
}
```

容量不足などで保存に失敗したときに[標準ダイアログ](../dialogs/#使えるようにする)を表示するには、[設定画面](../settings/#設定画面)（**Window → Saven → Settings → Dialogs**）で次の 2 項目を設定します。`Save` と `SaveAsync` の両方に適用されます。

- **Recovery Dialog Mode** で **Saven Default** を選びます。
- **Dialog Presenter** で **Canvas Prefab** または **UI Toolkit Prefab** を選びます。

### 保存回数と UTC の保存時刻を取得する

クラウドセーブとどちらが新しいかを比べたり、前回の保存からどれくらいゲームを閉じていたかを調べたりできます。初期化した後、ゲームスレッドから `TryGetSaveMetadata<T>()` を呼びます。直前の保存の値が必要な場合は、`SaveAsync<T>()` の完了を待ってから取得します。

```csharp
if (SavenManager.TryGetSaveMetadata<PlayerProgress>(out var saveCount, out var savedUtc))
{
    Debug.Log($"保存 {saveCount} 回目、UTC {savedUtc:O}");
    var elapsed = System.DateTime.UtcNow - savedUtc;
    if (elapsed >= System.TimeSpan.Zero)
        Debug.Log($"前回の保存から {elapsed.TotalMinutes:F0} 分経過");
}
```

ファイルがまだなければ `false` が返ります。ヘッダーの破損や読み取りエラーは例外で通知されます。バックアップからロード済みの場合は、そのバックアップの値を返します。暗号化セーブではヘッダーだけを認証・復号します。データ本体の検証は通常のロードで行います。DI で利用する `SavenService` にも同じ API があります。

### 前回の起動からの経過時間を調べる

`savedUtc` は保存のたびに更新されます。例えば 10 時に起動して 11 時に保存し、12 時に再起動すると、前回の保存からは 1 時間、前回の起動からは 2 時間です。

起動時刻を記録するには、`PlayerProgress` に `public long LastLaunchUnixSeconds;` を追加します。[起動時の例](#流れ) の `var progress = SavenManager.Get<PlayerProgress>();` の直後に、次のコードを入れてください。

```csharp
var now = System.DateTimeOffset.UtcNow.ToUnixTimeSeconds();
var previous = progress.LastLaunchUnixSeconds;
if (previous > 0 && now >= previous)
{
    var elapsed = System.TimeSpan.FromSeconds(now - previous);
    Debug.Log($"前回の起動から {elapsed.TotalHours:F1} 時間経過");
}

progress.LastLaunchUnixSeconds = now;
```

初回は時刻の記録だけを行います。例の最後の `SaveAll()` で今回の起動時刻も保存されます。どちらの計算も端末の時計を使うため、時計を変更すると実際の経過時間とずれることがあります。

## 読み込み結果を確認する・リセットする

初期化後に `SavenManager.GetState<PlayerProgress>().LoadStatus` を確認します。レベルが初期値でも、初回起動と復旧待ちを区別できます。

| `SavenLoadStatus` | 読み込み結果 |
| --- | --- |
| `NoSave` | ファイルがなく、初期値を使用。リセット直後もこの状態 |
| `Loaded` | 本体を読み込み済み |
| `RecoveredFromBackup` / `RecoveredFromTemporary` | バックアップまたは一時ファイルから復旧 |
| `Imported` / `RestoredFromCloud` | 旧セーブから取り込み、またはクラウドから復元 |
| `RecoveryPending` | 読み込みに失敗し、復旧方法の選択待ち |
| `DefaultedAfterInvalidData` | 「はじめから遊ぶ」で初期データを保存済み |

**リセットは対象のセーブを削除します。** プレイヤーが削除を確定した後に呼びます。復旧待ちの場合は [復旧方法の選択](../dialogs/#起動時に読み込めなかったとき) を使ってください。

```csharp
await SavenManager.ResetAsync<PlayerProgress>();
var resetProgress = SavenManager.Get<PlayerProgress>();
Debug.Log($"リセット後のレベル {resetProgress.Level}");
```

クラウドと連携している場合は、[リセット後の同期](../cloud-save/#同期点とリセット) も確認してください。

## セーブが壊れていたとき

読み込めず、バックアップからも復旧できないセーブには初期データを用意します。壊れたファイルは上書きされず、そのモデルの保存・リセット・一括保存は止まります。

| 確認する API | 内容 |
| --- | --- |
| `GetState<T>().LoadStatus` | `RecoveryPending` なら復旧待ち |
| `GetState<T>().PendingLoadError` | 読み込めなかった理由 |
| `HasPendingLoadRecovery` | 復旧待ちのモデルが 1 つでもあれば `true` |

**Dialog Presenter** を設定して `await SavenManager.RecoverAsync()` を呼ぶと、「もう一度読み込む」「はじめから遊ぶ」を表示します。両方の **Recovery Dialog Mode** で呼べます。Presenter が未設定の場合、`RecoverAsync()` は `InvalidOperationException` を投げ、初期化済みのモデルと保護は維持されます。[標準ダイアログの設定](../dialogs/#使えるようにする) · [ゲーム独自の画面を出す](../dialogs/#ゲーム独自の画面を出す)

復旧で `Model` が差し替わると `GetState<T>().Reloaded` が呼ばれます。モデルを保持している画面は、ここで取得し直してください。

## 設定をまとめて登録する

登録をひとまとめにしたい場合は `SavenConfiguration` を使います。[DI](../di/) や [スキーマ移行](../schema-migration/)、[Importer](../importer/) もこの形で登録します。

```csharp
var configuration = new SavenConfiguration();
configuration.Register<PlayerProgress>("progress.dat");
SavenManager.Initialize(configuration);
```

## 同期と非同期の初期化

以下は起動時の登録と初期化を置き換える例です。同期版と非同期版のどちらか一方を使います。

| API | 特徴 |
| --- | --- |
| `Initialize()`（標準） | その場で読み込みを終え、戻った時点で `Get<T>()` を使えます |
| `InitializeAsync()` | 非同期の Importer を登録した場合は必須です。JSON 系はワーカースレッドで読み込み、フレーム落ちを抑えます |

同期・非同期とも、構成引数や Dialog Presenter の有無にかかわらず、読み込みとバックアップなどの自動復旧を終えると完了します。自動復旧できないセーブには初期データを用意し、標準ダイアログは明示的に呼び出すまで表示しません。

非同期の Importer を登録していると、初期化後も同期の `Initialize()` は例外を投げます。

ワーカースレッドでの読み込みは **Settings → Save Settings → Allow Worker Deserialization** で切り替えられます（既定はオン）。問題が出た場合はオフにしてください。

### どちらを使うか

迷ったら `Initialize()` を使ってください。戻った時点で初期化が終わっているので、次の行からすぐ `Get<T>()` できます。

ただし、**読み込みが終わるまでメインスレッドが待つため、画面の更新も止まります。** データが少なければ既定の JsonUtility で十分です。所持品などのデータが多くなる見込みなら、[実機での読み込み時間の比較](../serializers/#速度とサイズ)を参考に、リリース前に MemoryPack などの高速なシリアライザを検討してください。

```csharp
void Awake()
{
    SavenManager.Register<PlayerProgress>("progress.dat");
    SavenManager.Initialize();
    var progress = SavenManager.Get<PlayerProgress>(); // すぐ使える
}
```

`Awake` や `Start` の中で初期化する場合は、`Initialize()` が向いています。DI を使う場合は、起動シーンで初期化してからコンテナに登録します。[DI 連携](../di/#初期化の流れ)

`InitializeAsync()` を選ぶのは次の場合です。

- 非同期の Importer（`ISavenAsyncImporter<T>`）を登録している
- セーブが大きく、ロード画面のアニメーションなどを止めずに読み込みたい

```csharp
async void Start()
{
    SavenManager.Register<PlayerProgress>("progress.dat");
    await SavenManager.InitializeAsync();
    var progress = SavenManager.Get<PlayerProgress>();
}
```

ワーカースレッドで読み込むのは、JsonUtility と Newtonsoft.Json で、スキーマ移行を登録していない場合です。それ以外のシリアライザ、またはスキーマ移行を登録している場合は、`InitializeAsync()` でもメインスレッドで読み込みます。移行処理はゲーム側のコードなので、メインスレッドで動かします。

## 初期化の完了を待つ

別のスクリプトで初期化を始めた場合は、次のように読み込みと自動復旧の完了を待てます。初期化済みならすぐに次の行に進みます。

```csharp
// 初期化を始めるのは別のスクリプト
await SavenManager.WhenInitializedAsync();
var progress = SavenManager.Get<PlayerProgress>();
```

待たずに確認だけする場合は `SavenManager.IsInitialized` を使います。初期化が完了していれば `true`、開始前・実行中・失敗後は `false` です。

コールバックで受け取る場合は `SavenManager.OnInitialized(callback)` を使います。戻り値の `IDisposable` を `OnDisable` などで破棄すると、登録を解除できます。

初期化に失敗すると、`WhenInitializedAsync()` を待っている側にも同じ例外が伝わります。

**どちらの方法も、復旧ダイアログでのプレイヤーの選択は待ちません。** 標準ダイアログを使う場合は、初期化に続けて `RecoverAsync()` の完了も待ちます。

## シーンが 1 つのゲームで復旧ダイアログを使いたい場合

起動処理で復旧を待っていても、ほかのスクリプトの `Awake()` や `Start()` は実行されます。たとえば、プレイヤーが「もう一度読み込む」を選ぶ前にレベルを表示すると、モデルがまだ初期データのままなので「レベル 1」と表示してしまいます。

```mermaid
sequenceDiagram
    participant Startup as SaveStartup
    participant Saven as SavenManager
    participant Player as プレイヤー
    participant Level as LevelDisplay
    Startup->>Saven: Awake(): 初期化と RecoverAsync()
    Saven->>Player: 復旧ダイアログを表示
    Level->>Saven: Start(): 待たずに Get()
    Saven-->>Level: 初期データ（レベル 1）を表示してしまう
    Player->>Saven: 「もう一度読み込む」を選ぶ
    Saven-->>Startup: 復旧が完了（Ready が完了）
    Startup-->>Level: await Ready で待っていれば、ここで再開
    Level->>Saven: Get()
    Saven-->>Level: 復旧したデータを表示
```

これを防ぐには、**セーブデータを使うすべてのスクリプトで、初期化と復旧の両方が終わるまで待ちます**。次の例では、この 2 つの処理をまとめた `Task` に `Ready` という名前を付け、各スクリプトで `await` します。

1. [クイックスタート](https://github.com/IShix-g/Saven#クイックスタート)の `PlayerProgress` を用意し、[Dialog Presenter を設定](../dialogs/#使えるようにする)します。登録と初期化が重複しないように、シーンから `SaveExample` を外します。
2. 空の GameObject に次の `SaveStartup.cs` を 1 つだけ追加します。ゲーム開始時から有効にしておきます。

```csharp
using System.Threading.Tasks;
using Saven;
using UnityEngine;

public sealed class SaveStartup : MonoBehaviour
{
    public Task Ready { get; private set; }

    void Awake()
    {
        Ready = LoadAsync();
    }

    async Task LoadAsync()
    {
        // 同じシーンを開き直したときは、登録と初期化を繰り返さない
        if (!SavenManager.IsInitialized)
        {
            SavenManager.Register<PlayerProgress>("progress.dat");
            await SavenManager.InitializeAsync();
        }

        await SavenManager.RecoverAsync();
    }
}
```

3. 次の `LevelDisplay.cs` をレベル表示用の GameObject に追加します。Inspector の **Startup** 欄に、手順 2 の GameObject をドラッグしてください。

```csharp
using Saven;
using UnityEngine;

public sealed class LevelDisplay : MonoBehaviour
{
    [SerializeField] SaveStartup startup = null;

    async void Start()
    {
        await startup.Ready;
        if (this == null) return;

        var progress = SavenManager.Get<PlayerProgress>();
        Debug.Log($"レベル {progress.Level}");
    }
}
```

`Ready` は `SaveStartup.Awake()` で用意するので、利用側は `Start()` で待ちます。復旧が必要なときは、プレイヤーが選択して復旧が終わってから Console にレベルが表示されます。

所持品画面やプレイヤーの位置を復元する処理にも、同じ待機処理が必要です。`Start()` で待っていても `Update()` やボタンの処理は動くので、そこからも復旧前にデータを使わないようにしてください。

ゲームの各機能が Saven の初期化や復旧のタイミングに依存するため、[起動シーンに待機処理をまとめる方法](#起動シーンで復旧を待つ)がおすすめです。シーンを増やせず、すべての利用箇所で待つのが難しい場合は、標準ダイアログを省いて自動復旧だけを使う方法もあります。自動復旧できなかったモデルには[復旧待ちの保存制限](#セーブが壊れていたとき)が続きます。

## 起動シーンで復旧を待つ

最初に開くシーンを `Loading`、実際に遊ぶシーンを `Game` とします。`Loading` で初期化と復旧を済ませてから `Game` に移ると、ゲーム側では待機処理を一切書かずに `Awake()` からセーブデータを使えます。

```mermaid
flowchart LR
    subgraph LoadingScene["Loading（起動シーン）"]
        Init["InitializeAsync()"] --> Recover["RecoverAsync()"]
    end
    subgraph GameScene["Game"]
        Use["Awake() から<br>セーブデータを<br>使う"]
    end
    Recover -- "Game を読み込む" --> Use
    Direct["Editor で Game から直接 Play"] -. "同期の Initialize()" .-> Use
```

点線は、Editor で `Game` から直接 Play したときの経路です。[Editor でゲームシーンから直接 Play する](#editor-でゲームシーンから直接-play-する) を参照してください。

[Dialog Presenter を設定](../dialogs/#使えるようにする)し、型を登録した後に次の順で呼び出します。

```csharp
await SavenManager.InitializeAsync();
// クラウド連携がある場合は、ここで復元を試す。
await SavenManager.RecoverAsync();
```

`RecoverAsync()` は復旧待ちのセーブがなければすぐに完了します。復旧待ちがあれば、すべて解決するまで待ちます。

<details>
<summary>サンプルコードを見る（ロード画面を表示したままゲームシーンに移る）</summary>

1. [クイックスタート](https://github.com/IShix-g/Saven#クイックスタート)の `PlayerProgress` を用意し、ビルドのシーンリストに `Loading`、`Game` の順に追加します。`Game` からは `SaveExample` や、先ほどの例の `SaveStartup` と `LevelDisplay` を外します。
2. `Loading` シーンのルートに空の GameObject を作り、次の `LoadObject.cs` をアタッチします。子にロード画面用の Canvas を置き、**Render Mode** を **Screen Space - Overlay** にします。
3. [標準の復旧ダイアログ](../dialogs/#使えるようにする)の手順で **Dialog Presenter** を設定します。この例では `RecoverAsync()` ですべての復旧が終わるまで待ってから、ゲームシーンに進みます。ロード画面がダイアログの表示や操作を妨げないようにしてください。

```csharp
using Saven;
using UnityEngine;
using UnityEngine.SceneManagement;

public sealed class LoadObject : MonoBehaviour
{
    [SerializeField] bool unloadUnusedAssets = false;

    static void RegisterSaves()
    {
        SavenManager.Register<PlayerProgress>("progress.dat");
    }

    void Awake()
    {
        DontDestroyOnLoad(gameObject);
    }

    async void Start()
    {
        // 最初にロード画面を表示する
        await Awaitable.NextFrameAsync();

        RegisterSaves();
        await SavenManager.InitializeAsync();
        await SavenManager.RecoverAsync();

        await SceneManager.LoadSceneAsync("Game", LoadSceneMode.Single);

        if (unloadUnusedAssets)
            await Resources.UnloadUnusedAssets();

        Destroy(gameObject);
    }
}
```

`DontDestroyOnLoad` でシーンの切り替え中も子の Canvas が残ります。最後に `LoadObject` を GameObject ごと削除すると、ロード画面も閉じます。`Game` 側でセーブの登録や初期化を繰り返す必要はありません。

`LoadSceneMode.Single` では Unity が未使用アセットを自動で解放します。通常は **Unload Unused Assets** をオフのままにし、遷移後に追加の解放が必要な場合だけオンにしてください。

</details>

ゲームシーンでレベルを表示するには、次の `GameLevelDisplay.cs` を `Game` の空の GameObject に追加します。起動処理への参照も `await` も要りません。

```csharp
using Saven;
using UnityEngine;

public sealed class GameLevelDisplay : MonoBehaviour
{
    void Awake()
    {
        var progress = SavenManager.Get<PlayerProgress>();
        Debug.Log($"レベル {progress.Level}");
    }
}
```

### Editor でゲームシーンから直接 Play する

起動シーンを用意すると、ゲーム側のコードはシンプルになります。ただし、このまま `Game` を開いて Play すると、`Loading` で行うはずの初期化が抜けてしまいます。

毎回 `Loading` を開き直さずに済むように、**Editor で `Loading` 以外から Play したときだけ、同期版の `Initialize()` で読み込みを済ませます**。同期版は読み込みが終わるまで次に進まないので、先ほどの `GameLevelDisplay` をそのまま使えます。

1. 上の「サンプルコードを見る」を開き、`LoadObject.cs` を用意します。
2. `LoadObject` クラスの中に、次のコードを追加します。`RegisterSaves()` の下、`Awake()` の前に貼り付けてください。`Game` に `LoadObject` を追加する必要はありません。

```csharp
#if UNITY_EDITOR
[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
static void InitializeForDirectPlay()
{
    // 起動シーンから Play したときは、通常の起動処理に任せる
    if (SceneManager.GetActiveScene().name == "Loading")
        return;

    RegisterSaves();
    SavenManager.Initialize();

    if (SavenManager.HasPendingLoadRecovery)
        Debug.LogWarning("復旧が必要です。Play を止めて Loading から再生してください。");
}
#endif
```

3. `Game` だけを開いて Play し、Console に保存済みのレベル（初回は 1）が表示されることを確認します。シーン名を変えた場合は、上の `"Loading"` と `LoadSceneAsync("Game", ...)` を合わせて変更してください。ゲームシーンが複数あっても、`Loading` 以外から Play すればこのコードが動きます。

`#if UNITY_EDITOR` で囲んだ部分はビルドに含まれません。[`BeforeSceneLoad`](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/RuntimeInitializeLoadType.BeforeSceneLoad.html) で Play 開始時に一度だけ、最初のシーンの `Awake()` より先に実行します。どちらの経路でも同じ `RegisterSaves()` を使うので、保存する型を追加するときは 1 か所だけ変更します。

| 確認したいこと | Play を始めるシーン |
| --- | --- |
| レベル表示やキャラクターの動き | `Game` から直接 Play |
| 復旧ダイアログ、クラウドからの復元、シーン遷移 | `Loading` から Play |

直接 Play では自動復旧まで行い、復旧ダイアログは表示しません。復旧待ちの警告が出たら、モデルは初期データのままなので、Play を止めて `Loading` から再生してください。[非同期の Importer](../importer/) を登録している場合は同期初期化が使えないため、このコードを追加せず `Loading` から再生します。

<details>
<summary>オプション: すべてのシーンに AppBootstrapper を置く</summary>

ゲーム全体で一度だけ必要な初期化（Saven や共有プラグインなど）を、各シーンに置く `AppBootstrapper` にまとめる方法です。起動シーンの処理と直接 Play の処理を 1 つのコンポーネントで扱えます。この方法を使う場合、`LoadObject` と上の `InitializeForDirectPlay()` は不要です。

1. 空の GameObject に次の `AppBootstrapper.cs` をアタッチして Prefab にします。ほかのコンポーネントは同じ GameObject に置かないでください。
2. ビルドのシーンリストにあるすべてのシーンのルートに Prefab を置き、`Loading` のインスタンスだけ **Is Boot Scene** をオンにします。

- **`Loading`**: セーブを非同期で読み込み、復旧を待ってから `Game` を読み込みます。
- **それ以外のシーン**: `Loading` を通っていれば、何もせずに削除されます。Editor で直接 Play したときだけ、同期で読み込みます。

```csharp
using System;
using Saven;
using UnityEngine;
using UnityEngine.SceneManagement;

// ほかのスクリプトより先に Awake() を実行する（DI のコンテナより先にも実行される値）
[DefaultExecutionOrder(-1_000_000_100)]
public sealed class AppBootstrapper : MonoBehaviour
{
    [SerializeField] bool _isBootScene;

    static AppBootstrapper s_instance;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetInstance() => s_instance = null;

    static void RegisterSaves()
    {
        SavenManager.Register<PlayerProgress>("progress.dat");
    }

    void Awake()
    {
        if (s_instance != null)
        {
            Destroy(gameObject);
            return;
        }

        s_instance = this;
        DontDestroyOnLoad(gameObject);

        if (_isBootScene)
            Boot();
        else
            InitializeForDirectPlay();
    }

    async void Boot()
    {
        try
        {
            RegisterSaves();
            await SavenManager.InitializeAsync();
            await SavenManager.RecoverAsync();
            // 共有プラグインなど、ゲーム全体で一度だけ必要な初期化もここで待つ
            await SceneManager.LoadSceneAsync("Game");
        }
        catch (Exception error)
        {
            Debug.LogException(error);
        }
    }

    static void InitializeForDirectPlay()
    {
#if UNITY_EDITOR
        // Editor でゲームシーンから直接 Play したときだけ同期で読み込む
        RegisterSaves();
        SavenManager.Initialize();

        if (SavenManager.HasPendingLoadRecovery)
            Debug.LogWarning("復旧が必要です。Play を止めて Loading から再生してください。");
#endif
    }
}
```

- **実行順**: `Game` のスクリプトが `Awake()` でセーブデータを使うため、`AppBootstrapper` の `Awake()` はそれより先に実行する必要があります。`BeforeSceneLoad` を使う上の方法と違い、`DefaultExecutionOrder` で順番を保証します。
- **置き忘れ**: `AppBootstrapper` を置き忘れたシーンを Editor から直接 Play すると、セーブデータを使う箇所で例外が出るので、すぐに気づけます。ビルドは常に `Loading` から始まるため、置き忘れても動作は変わりません。
- **シーン名**: 起動シーンかどうかをシーン名ではなく **Is Boot Scene** で判定するので、シーンを増やしてもコードを変更する必要はありません。

DI と組み合わせる場合は [DI 連携](../di/#appbootstrapper-を使う場合) を参照してください。

</details>

## 保存の流れ

手動保存では、メインスレッドで保存する値を取り出し、通常はバックグラウンドでファイルに書き込みます。WebGL、再生していない Editor、Pause 時は同期で書き込みます。保存中の追加要求は前の書き込みが終わるまで待ち、待機中の要求を 1 回にまとめます。

ファイルの差し替えや書き込み後の検証については [バックアップと検証の仕組み](../data-safety/) を参照してください。

## シリアライザの選び方

既定は JsonUtility です。`Dictionary` を JSON に保存したい場合は Newtonsoft.Json、処理時間やサイズを重視する場合は MemoryPack や MessagePack v3 を検討してください。[保存できる値](../serializers/#保存できる値) と [実機での比較](../serializers/#速度とサイズ) を確認し、公開前に [Release モード](../settings/#release-モード) で形式を固定します。

## バージョンを固定してインストールする

[インストール用の Git URL](https://github.com/IShix-g/Saven#インストール) の末尾に `#` と使用する公開タグまたはコミットのハッシュを付けます。

## 関連

- [自動保存](../auto-save/)
- [DI 連携](../di/)
- [保存できないときのダイアログ](../dialogs/)
