---
title: "目的別ガイド"
description: やりたいことや困っていることから、読むページを探せます。
---

やりたいことや困っていることから、読むページを探せます。

## 保存とデバッグ

| やりたいこと | 読むページ |
| --- | --- |
| 進行と設定を分けて保存する | [複数のモデルを登録する](../getting-started/) · [一括保存と完了通知](../getting-started/#まとめて保存する) |
| ロード画面で初期化を待つ | [同期と非同期の選択](../getting-started/#同期と非同期の初期化) · [別のスクリプトで待つ](../getting-started/#初期化の完了を待つ) |
| セーブが壊れたときの起動方式を選ぶ | [3つの方式の比較](../save-protection/) · [取り戻せる進行](../save-protection/#以前の進行をどこまで取り戻せるか) |
| 復旧ダイアログを使いたい | [シーンが 1 つの場合](../getting-started/#シーンが-1-つのゲームで復旧ダイアログを使いたい場合) · [起動シーンを用意する場合](../getting-started/#起動シーンで復旧を待つ) · [Editor での動作確認](../getting-started/#editor-でゲームシーンから直接-play-する) |
| 一定時間ごとやアプリ休止時に保存する | [自動保存の設定と保存前イベント](../auto-save/) |
| 保存回数や日時を表示する、最初からやり直す | [保存回数と UTC 時刻](../getting-started/#保存回数と-utc-の保存時刻を取得する) · [リセット](../getting-started/#読み込み結果を確認するリセットする) |
| Editor で値を調べる、テスト用の状態を残す | [Play 中のプレビュー](../save-file-viewer/#play-中のプレビュー) · [スナップショット](../save-file-viewer/#スナップショット) |

## 保存できないとき・値が戻らないとき

| 症状や疑問 | 確認するところ |
| --- | --- |
| 一部の値だけ戻らない | 既定の JsonUtility ではプロパティと `Dictionary` は保存されません。[保存できる値の一覧](../serializers/#保存できる値) |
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
| アップデートで Saven の保存項目を変更する | [スキーマの移行](../schema-migration/) |
| 別の端末に進行を引き継ぐ | [クラウド SDK と連携して比較・送信・復元する](../cloud-save/) |
| 端末のファイルを暗号化する | [iOS・Android の端末鍵と AES-256-GCM](../encryption/) · [独自の暗号化](../encryption/#独自の暗号化) |
| DI でセーブを受け取る | [VContainer](../di/#vcontainer) · [Reflex](../di/#reflex) |
| ファイルの読み書きと復旧を自分で管理する | [低レベル API](../advanced-api/) |
| 公開前に保存先や形式を固定する | [設定一覧](../settings/) · [Release モード](../settings/#release-モード) |
