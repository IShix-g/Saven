# 保存と読み込みの基本

初めての方は [インストール](../../README.md#インストール) と [そのまま動かせる例](../../README.md#クイックスタート) から始めてください。

ここではゲームの進行と音量を別々に保存します。

[保存方法](#保存の使い方) · [復旧待ちの確認](#セーブが壊れていたとき) · [非同期初期化](#どちらを使うか)

## 流れ

[クイックスタート](../../README.md#クイックスタート) の `PlayerProgress` に加えて、設定用のクラスを用意します。

```csharp
[System.Serializable]
public sealed class GameSettings
{
    public float volume;
}
```

起動時に Unity のメインスレッドで、すべての型を登録してから一度だけ初期化します。クイックスタートの `async void Start()` を、次のメソッドに丸ごと置き換えてください。

```csharp
void Start()
{
    SavenManager.Register<PlayerProgress>("progress.dat");
    SavenManager.Register<GameSettings>("settings.dat", () => new GameSettings { volume = 0.8f });
    SavenManager.Initialize();

    if (SavenManager.HasPendingLoadRecovery)
    {
        Debug.LogWarning("セーブの復旧待ちです");
        return;
    }

    var progress = SavenManager.Get<PlayerProgress>();
    var settings = SavenManager.Get<GameSettings>();
    Debug.Log($"Level {progress.level}, 音量 {settings.volume}");

    progress.level++;
    settings.volume = 0.5f;
    SavenManager.SaveAll();
}
```

初回は音量が `0.8`、保存完了後の次の起動では `0.5` になります。`Get<T>()` はメモリ上のモデルを返します。`SaveAll()` は進行と音量をまとめて保存し、完了を待たずに次の処理へ進みます。

- セーブがなければ既定のモデルを作ります。音量のように初期値を指定するには、`Register` に生成関数を渡します。
- 既定の保存先は `Application.persistentDataPath/Saven/<ファイル名>` です。同じ型は 1 回だけ登録し、型ごとに別のファイル名を使います。シーンを開き直すたびに再登録しないよう、登録処理は起動時の 1 か所にまとめます。
- 復旧待ちのときは [読み込みエラーを確認](#セーブが壊れていたとき) してください。リセット・復旧・クラウド復元でモデルが差し替わったら、`Get<T>()` で取得し直します。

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

容量不足などで保存に失敗したときに[標準ダイアログ](dialogs.md#使えるようにする)を表示するには、[設定画面](settings.md#設定画面)（**Window → Saven → Settings → Dialogs**）で次の 2 項目を設定します。`Save` と `SaveAsync` の両方に適用されます。

- **Recovery Dialog Mode** で **Saven Default** を選びます。
- **Dialog Presenter** で **Canvas Prefab** または **UI Toolkit Prefab** を選びます。

### 保存回数と UTC の保存時刻を取得する

初期化した後、ゲームスレッドから `TryGetSaveMetadata<T>()` を呼びます。直前の保存の値が必要な場合は、`SaveAsync<T>()` の完了を待ってから取得します。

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

起動時刻を記録するには、`PlayerProgress` に `public long lastLaunchUnixSeconds;` を追加します。[起動時の例](#流れ) の `var progress = SavenManager.Get<PlayerProgress>();` の直後に、次のコードを入れてください。

```csharp
var now = System.DateTimeOffset.UtcNow.ToUnixTimeSeconds();
var previous = progress.lastLaunchUnixSeconds;
if (previous > 0 && now >= previous)
{
    var elapsed = System.TimeSpan.FromSeconds(now - previous);
    Debug.Log($"前回の起動から {elapsed.TotalHours:F1} 時間経過");
}

progress.lastLaunchUnixSeconds = now;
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

**リセットは対象のセーブを削除します。** プレイヤーが削除を確定した後に呼びます。復旧待ちの場合は [復旧方法の選択](dialogs.md#起動時に読み込めなかったとき) を使ってください。

```csharp
await SavenManager.ResetAsync<PlayerProgress>();
var resetProgress = SavenManager.Get<PlayerProgress>();
Debug.Log($"リセット後のレベル {resetProgress.level}");
```

クラウドと連携している場合は、[リセット後の同期](cloud-save.md#同期点とリセット) も確認してください。

## セーブが壊れていたとき

読み込めず、バックアップからも復旧できないセーブには初期データを用意します。壊れたファイルは上書きされず、そのモデルの保存・リセット・一括保存は止まります。

| 確認する API | 内容 |
| --- | --- |
| `GetState<T>().LoadStatus` | `RecoveryPending` なら復旧待ち |
| `GetState<T>().PendingLoadError` | 読み込めなかった理由 |
| `HasPendingLoadRecovery` | 復旧待ちのモデルが 1 つでもあれば `true` |

**Dialog Presenter** を設定して `await SavenManager.RecoverAsync()` を呼ぶと、「もう一度読み込む」「はじめから遊ぶ」を表示します。両方の **Recovery Dialog Mode** で呼べます。Presenter が未設定の場合、`RecoverAsync()` は `InvalidOperationException` を投げ、初期化済みのモデルと保護は維持されます。[標準ダイアログの設定](dialogs.md#使えるようにする) · [ゲーム独自の画面を出す](dialogs.md#ゲーム独自の画面を出す)

復旧で `Model` が差し替わると `GetState<T>().Reloaded` が呼ばれます。モデルを保持している画面は、ここで取得し直してください。

## 設定をまとめて登録する

登録をひとまとめにしたい場合は `SavenConfiguration` を使います。[DI](di.md) や [スキーマ移行](schema-migration.md)、[Importer](importer.md) もこの形で登録します。

```csharp
var configuration = new SavenConfiguration();
configuration.Register<PlayerProgress>("progress.dat");
SavenManager.Initialize(configuration);
```

## 同期と非同期の初期化

以下は起動時の登録と初期化を置き換える例です。同期版と非同期版のどちらか一方を使います。

| API | 特徴 |
| --- | --- |
| `Initialize()`（標準） | その場で読み込みを終えます。DI の登録処理の中からも呼べます |
| `InitializeAsync()` | 非同期の Importer を登録した場合は必須です。JSON 系はワーカースレッドで読み込み、フレーム落ちを抑えます |

同期・非同期とも、構成引数や Dialog Presenter の有無にかかわらず、読み込みとバックアップなどの自動復旧を終えると完了します。自動復旧できないセーブには初期データを用意し、標準ダイアログは明示的に呼び出すまで表示しません。

同じ構成での読み込みは 1 回だけです。非同期の Importer を登録していると、初期化後も同期の `Initialize()` は例外を投げます。

ワーカースレッドでの読み込みは **Settings → Save Settings → Allow Worker Deserialization** で切り替えられます（既定はオン）。問題が出た場合はオフにしてください。

### どちらを使うか

迷ったら `Initialize()` を使ってください。戻った時点で初期化が終わっているので、次の行からすぐ `Get<T>()` できます。

ただし、**読み込みが終わるまでメインスレッドが待つため、画面の更新も止まります。** データが少なければ既定の JsonUtility で十分です。所持品などのデータが多くなる見込みなら、[実機での読み込み時間の比較](serializers.md#速度とサイズ)を参考に、リリース前に MemoryPack などの高速なシリアライザを検討してください。

```csharp
void Awake()
{
    SavenManager.Register<PlayerProgress>("progress.dat");
    SavenManager.Initialize();
    var progress = SavenManager.Get<PlayerProgress>(); // すぐ使える
}
```

`Awake` や `Start`、DI コンテナを組み立てる処理の中で初期化する場合は、`Initialize()` が向いています。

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

標準の復旧を待つ処理は、初期化の後に `RecoverAsync()` を追加します。同期の `Initialize()` の後からも呼べます。同期初期化を行ったシーンで表示するか、復旧専用シーンへ移ってから呼び出せます。

```csharp
await SavenManager.InitializeAsync();
// クラウド連携がある場合は、ここで復元を試す。
await SavenManager.RecoverAsync();
```

復旧を終えてからシーンを切り替える場合は、`RecoverAsync()` の完了を待ちます。待機中にロード画面を表示する場合は、復旧ダイアログを覆ったり入力を遮ったりしないようにしてください。

ワーカースレッドで読み込むのは、JsonUtility と Newtonsoft.Json で、スキーマ移行を登録していない場合です。それ以外のシリアライザ、またはスキーマ移行を登録している場合は、`InitializeAsync()` でもメインスレッドで読み込みます。移行処理はゲーム側のコードなので、メインスレッドで動かします。

ゲーム開始時にセーブが必要なら、起動用のロードシーンで `InitializeAsync()` の完了を待ってからゲームシーンに移ると、ゲーム側の `Awake()` から読み込み済みのデータを使えます。

<details>
<summary>サンプルコードを見る（ロード画面を表示したままゲームシーンに移る）</summary>

1. ビルドのシーンリストに、起動用の `Loading` を先頭にして、次に `Game` を追加します。
2. `Loading` シーンのルートに空の GameObject を作り、次の `LoadObject.cs` をアタッチします。子にロード画面用の Canvas を置き、**Render Mode** を **Screen Space - Overlay** にします。
3. [標準の復旧ダイアログ](dialogs.md#使えるようにする)の手順で **Dialog Presenter** を設定します。この例では `RecoverAsync()` ですべての復旧が終わるまで待ってから、ゲームシーンに進みます。ロード画面がダイアログの表示や操作を妨げないようにしてください。

```csharp
using Saven;
using UnityEngine;
using UnityEngine.SceneManagement;

public sealed class LoadObject : MonoBehaviour
{
    [SerializeField] bool unloadUnusedAssets = false;

    void Awake()
    {
        DontDestroyOnLoad(gameObject);
    }

    async void Start()
    {
        // 最初にロード画面を表示する
        await Awaitable.NextFrameAsync();

        SavenManager.Register<PlayerProgress>("progress.dat");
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

## 初期化の完了を待つ

初期化する場所と、データを使う場所が別の場合に使います。
`WhenInitializedAsync()` と `OnInitialized(callback)` は、どちらも読み込み時点で通知されます。

```csharp
// 初期化はしない。初期化済みならすぐ完了する
await SavenManager.WhenInitializedAsync();
var progress = SavenManager.Get<PlayerProgress>();
```

コールバックで受け取る場合は `SavenManager.OnInitialized(callback)` を使います。戻り値の `IDisposable` を `OnDisable` などで破棄すると、登録を解除できます。

初期化が失敗すると、待っている側にも同じ例外が伝わります。

## 保存の流れ

手動保存では、メインスレッドで保存する値を取り出し、通常はバックグラウンドでファイルに書き込みます。WebGL、再生していない Editor、Pause 時は同期で書き込みます。保存中の追加要求は前の書き込みが終わるまで待ち、待機中の要求を 1 回にまとめます。

ファイルの差し替えや書き込み後の検証については [バックアップと検証の仕組み](data-safety.md) を参照してください。

## シリアライザの選び方

既定は JsonUtility です。`Dictionary` を JSON に保存したい場合は Newtonsoft.Json、処理時間やサイズを重視する場合は MemoryPack や MessagePack v3 を検討してください。[保存できる値](serializers.md#保存できる値) と [実機での比較](serializers.md#速度とサイズ) を確認し、公開前に [Release モード](settings.md#release-モード) で形式を固定します。

## バージョンを固定してインストールする

[インストール用の Git URL](../../README.md#インストール) の末尾に `#` と使用する公開タグまたはコミットのハッシュを付けます。

## 関連

- [自動保存](auto-save.md)
- [DI 連携](di.md)
- [保存できないときのダイアログ](dialogs.md)
