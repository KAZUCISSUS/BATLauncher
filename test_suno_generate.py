import unittest
from SunoGenerate.runner import plan, Failure
class Planning(unittest.TestCase):
    def setUp(self):
        self.settings={"accounts":["春","夏","秋","冬"],"category":"休日","count":5,"serials":dict.fromkeys("春夏秋冬","2705")}
        self.cfg={"handles":dict(zip("春夏秋冬",["spring","summer","autumn","winter"]))}
        self.plans=[["対象","アカウント","区分","スタイル名","Workspace","曲名（全パターン共通）","歌詞","回数","入力チェック"]]
        self.styles=[["スタイル名","スタイルプロンプト原文","Exclude 原文","除外の扱い","Style Influence"]]
        self.stock=[["歌詞ID","区分","アカウント","曲名","メモ","状態","連番","曲ID1","曲ID2","使用日","歌詞本文"]]
        for a in "春夏秋冬":
            self.plans.append(["ON",a,"休日",a,"休日",a,"なし" if a=="冬" else "あり",5,"準備完了"])
            self.styles.append([a,"Original style","[Exclude] Male voice","末尾追記",50])
            for n in range(5):
                if a!="冬": self.stock.append([a+str(n),"休日",a,a,"","未使用","","","","","[Intro]\nFixture"])
    def plan(self): return plan(self.settings,self.plans,self.styles,self.stock,self.cfg)
    def test_four_parallel_five(self):
        result=self.plan()
        self.assertEqual(sum(map(len,result.values())),20)
        self.assertEqual(result["春"][0]["title"],"2705 春")
        self.assertTrue(all(not x["vocal"] and x["row"]==0 for x in result["冬"]))
        self.assertTrue(all(len(x["lyrics"]) for x in result["春"]))
    def test_one(self):
        self.settings["accounts"]=["夏"];self.settings["count"]=1
        self.assertEqual(len(self.plan()["夏"]),1)
    def test_stock_short(self):
        self.stock.pop()
        with self.assertRaises(Failure): self.plan()
    def test_duplicate_account(self):
        self.cfg["handles"]["夏"]="spring"
        with self.assertRaises(Failure): self.plan()
    def test_event_filter(self):
        self.settings["accounts"]=["春"];self.settings["category"]="イベント";self.settings["count"]=1
        self.plans[1][2]="イベント";self.stock[1][1]="イベント"
        self.plans.append(["ON","春","イベント","春","イベント","他","なし",5,"準備完了"])
        with self.assertRaises(Failure): self.plan()
        self.settings["event"]="春"
        self.assertEqual(len(self.plan()["春"]),1)
if __name__=="__main__": unittest.main()
