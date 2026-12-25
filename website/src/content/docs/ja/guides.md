---
title: "目的別ガイド"
description: やりたいことや困っていることから、読むページを探せます。
---

やりたいことや困っていることから、読むページを探せます。

## 保存とデバッグ

| やりたいこと | 読むページ |
| --- | --- |
| ゲームに合う保存方法を選ぶ | [PlayerPrefs・JSON・バイナリ・SQLite の比較](../save-methods/) |
| セーブファイルの場所を調べる | [OS 別の保存場所と Android の設定](../save-data-location/) |
| 進行と設定を分けて保存する | [複数のモデルを登録する](../getting-started/) · [一括保存と完了通知](../getting-started/#一括保存する) |
| ロード画面で初期化を待つ | [同期と非同期の選択](../getting-started/#同期と非同期の初期化) · [別のスクリプトで待つ](../getting-started/#初期化の完了を待つ) |
| セーブが壊れたときの起動方式を選ぶ | [3つの方式の比較](../save-protection/) · [取り戻せる進行](../save-protection/#以前の進行をどこまで取り戻せるか) |
| 復旧ダイアログを使いたい | [シーンが 1 つの場合](../getting-started/#シーンが-1-つのゲームで復旧ダイアログを使いたい場合) · [起動シーンを用意する場合](../getting-started/#起動シーンで復旧を待つ) · [Editor での動作確認](../getting-started/#editor-でゲームシーンから直接-play-する) |
| 一定時間ごとやアプリ休止時に保存する | [自動保存の設定と保存前イベント](../auto-save/) · [終了時だけの保存が危険な理由](../save-on-quit/) |
| 保存回数や日時を表示する、最初からやり直す | [保存回数と UTC 時刻](../getting-started/#保存回数と-utc-の保存時刻を取得する) · [リセット](../getting-started/#読み込み結果を確認するリセットする) |
| Editor で値を調べる、テスト用の状態を残す | [Play 中のプレビュー](../save-file-viewer/#play-中のプレビュー) · [スナップショット](../save-file-viewer/#スナップショット) |

## 保存できないとき・値が戻らないとき

| 症状や疑問 | 確認するところ |
| --- | --- |
| セーブが消えた、進行が巻き戻った | [症状から原因を切り分ける](../save-data-loss/) |
| 一部の値だけ戻らない | [JsonUtility の失敗例と修正方法](../jsonutility/) · [保存できる値の一覧](../serializers/#保存できる値) |
| 初期値で起動し、保存もできない | 復旧待ちのモデルは上書きが止まります。[読み込みエラーの確認](../getting-started/#セーブが壊れていたとき) |
| 容量不足や読み込み失敗をプレイヤーに知らせたい | [標準ダイアログの設定](../dialogs/) · [32 言語の文言](../dialogs/#文言と対応言語) · [ゲーム独自の画面](../dialogs/#ゲーム独自の画面を出す) |
| 保存中にアプリが落ちたらどうなる？ | [読み込みと保存の図解](../save-recovery/) · [検証とバックアップの仕組み](../data-safety/) |
| セーブが消えたり壊れたりしたら取り戻せる？ | [方式ごとの比較表](../save-protection/#以前の進行をどこまで取り戻せるか) · [クラウドで追加できる保護](../save-protection/#クラウドで追加できる保護) |

## 導入・移行・リリースの詳細

| やりたいこと | 読むページ |
| --- | --- |
| 保存形式を選ぶ | [JsonUtility・Newtonsoft.Json・MemoryPack・MessagePack v3 の比較](../serializers/) · [独自形式](../serializers/#独自のシリアライザ) |
| 実機での負荷を比べる | [自動保存時のフレーム時間](../autosave-performance/) · [読み込み時間](../deserialization-performance/) |
| PlayerPrefs や独自形式から引き継ぐ | [初回だけ旧セーブを取り込む](../importer/) |
| アップデートで Saven の保存項目を変更する | [旧セーブの引き継ぎとテスト](../save-migration/) · [スキーマの移行](../schema-migration/) |
| 別の端末に進行を引き継ぐ | [クラウド SDK と連携して比較・送信・復元する](../cloud-save/) |
| 端末のファイルを暗号化する | [鍵の管理と機種変更の注意点](../save-encryption/) · [iOS・Android の端末鍵と AES-256-GCM](../encryption/) · [独自の暗号化](../encryption/#独自の暗号化) |
| DI でセーブを受け取る | [VContainer](../di/#vcontainer) · [Reflex](../di/#reflex) |
| セーブデータの一部だけをクラスに渡す | [DI なしでの使い方](../save-state-part/#di-なしで使う) · [VContainer / Reflex での登録](../save-state-part/#vcontainer--reflex-で登録する) |
| ファイルの読み書きと復旧を自分で管理する | [低レベル API](../advanced-api/) |
| 公開前に保存先や形式を固定する | [設定一覧](../settings/) · [Release モード](../settings/#release-モード) |

## 用語

ドキュメントでよく使う言葉です。

| 用語 | 意味 | 詳しく |
| --- | --- | --- |
| モデル | `Register<T>()` で登録した、保存するデータのクラス。`Get<T>()` で取得します | [保存と読み込みの基本](../getting-started/#流れ) |
| 一括保存 | 登録済みのすべてのモデルを 1 回でまとめて保存すること。`SaveAll()`・`SaveAllAsync()` と自動保存がこれにあたります | [一括保存](../getting-started/#一括保存する) |
| 同期初期化・非同期初期化 | `Initialize()` と `InitializeAsync()`。セーブを復旧できないときの動きが違います | [同期と非同期の初期化](../getting-started/#同期と非同期の初期化) |
| 自動復旧 | 本体が壊れていたとき、バックアップや一時ファイルから自動で読み込み直すこと | [読み込みの自動復旧](../data-safety/#読み込みの自動復旧) |
| 復旧待ち | `InitializeAsync()` で自動復旧できなかったモデルの状態（`RecoveryPending`）。初期データを返し、保存は止まります | [セーブが壊れていたとき](../getting-started/#セーブが壊れていたとき) |
| 退避 | 読めなかった元ファイルを消さずに `CorruptSaves/<ID>/` へ移すこと | [起動時に読み込めなかったとき](../dialogs/#起動時に読み込めなかったとき) |
| 代替の保存先 | 通常の保存先に書き込めないとき使う、保存フォルダー内の `Recovery/` | [別の保存先への切り替え](../data-safety/#別の保存先への切り替え) |
| Dialog Presenter | 標準ダイアログを表示する方法（Canvas Prefab / UI Toolkit Prefab） | [使えるようにする](../dialogs/#使えるようにする) |
| Recovery Dialog Mode | プレイ中の保存失敗の画面を Saven が出すか（Saven Default）、ゲームが出すか（Game Managed） | [違い](../dialogs/#recovery-dialog-mode-の違い) |
| 同期点 | 端末とクラウドのセーブが最後に一致したときの記録。どちらが進んだかの判定に使います | [同期状態の見方](../cloud-save/#同期状態の見方) |
| 競合（`Conflict`） | 同期点の後に端末とクラウドの両方が進んだ、または同期点がない状態。どちらを使うかはゲームが決めます | [競合を解決する](../cloud-save/#競合を解決する) |
| スキーマ移行 | アップデートで保存するフィールドを変えたとき、古いセーブを新しいモデルに変換すること | [スキーマ移行](../schema-migration/) |
| Importer | Saven のセーブがないときだけ、PlayerPrefs などの旧データを取り込む仕組み | [PlayerPrefs や独自形式からの移行](../importer/) |
