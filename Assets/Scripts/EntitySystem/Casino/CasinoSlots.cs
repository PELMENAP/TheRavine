using UnityEngine;
using UnityEngine.UI;


using System.Threading;
using System;
using Cysharp.Threading.Tasks;
using TMPro;
using LitMotion;

using TheRavine.Base;
using TheRavine.EntityControl;
using TheRavine.Events;

// The face of the slot machine. The server rolls and pays: this sends level, bet and card choice and animates the answer.
public class CasinoSlots : MonoBehaviour
{
    private const int InfoSeconds = 3;
    private const int ReplySeconds = 5;

    private CancellationTokenSource _cts = new();
    public const byte heightCasino = 4, lengthCasino = 5;
    private int[,] slots = new int[heightCasino, lengthCasino];
    [SerializeField] private byte distance = 150, animationSpeed = 1, countOfSpins = 10, levelCounting = 1;
    [SerializeField] private bool isAutoPlay = false;
    [SerializeField] private SlotLine[] slotLines;
    [SerializeField] private CasinoSlotPref currentPref;
    [SerializeField] private TextMeshProUGUI winText, costText, betText, bonusText;
    [SerializeField] private int betCount;
    [SerializeField] private UICasinoSlots uICasino;
    [SerializeField] private GameObject gamble, doubleWin, bonusGames, cardGame, x2hint, x3hint;
    [SerializeField] private Image gambleImage, gambleGameImage, hiddenImage;
    [SerializeField] private Sprite variant1, variant2, defaultVariant;
    private RectTransform[] slotsLinesTransforms = new RectTransform[heightCasino];
    private Image[,] slotsSprites = new Image[heightCasino, lengthCasino];
    private bool[,] slotsPainted = new bool[heightCasino, lengthCasino];
    private CalculateWin calculateWin;
    private PlayerEntity player;
    private EventBus bus;
    private CasinoResultEvent reply;
    private bool isSpin, awaiting;
    private long balance, limit;

    private void PaintSlot(int k, Color color)
    {
        slotsSprites[k / 10, k % 10].color = color;
        slotsPainted[k / 10, k % 10] = true;
    }

    private void Awake() {
        for(byte i = 0; i < heightCasino; i++)
        {
            for(byte j = 0; j < lengthCasino; j++)
            {
                slotsSprites[i, j] = slotLines[i].slots[j].GetComponent<Image>();
                slots[i, j] = RavineRandom.RangeInt(0, currentPref.slotCells.Length);
                slotsSprites[i, j].sprite = currentPref.slotCells[slots[i, j]].sprite;
            }
            slotsLinesTransforms[i] = slotLines[i].line.GetComponent<RectTransform>();
        }

        ChangeBetMod("10");

        AwaitAutoSpin().Forget();
    }

    // Once a second while the machine is on screen: plays by itself, or asks what the house would pay here.
    private async UniTaskVoid AwaitAutoSpin()
    {
        int idle = 0;
        while (!_cts.Token.IsCancellationRequested)
        {
            await UniTask.Delay(1000, cancellationToken: _cts.Token);
            if(!isActiveAndEnabled || isSpin || !Bind()) continue;
            if(isAutoPlay) TryToSpin();
            else if(idle++ % InfoSeconds == 0) player.RequestCasino(CasinoVerb.Info, levelCounting, betCount, 0);
        }
    }

    // The local player, once there is one.
    private bool Bind()
    {
        if(player != null && !player.IsDisposed) return true;
        if(!WorldAuthority.TryGetLocalClientId(out ulong id) || !ServiceLocator.Players.TryGetPlayerById(id, out AEntity entity) ||
            entity is not PlayerEntity local || local.IsDisposed) return false;

        bus?.Unsubscribe<CasinoResultEvent>(OnReply);
        player = local;
        bus = local.GetEntityComponent<EventBusComponent>().EventBus;
        bus.Subscribe<CasinoResultEvent>(OnReply);
        ShowHelp();
        return true;
    }

    public void TryToSpin()
    {
        if(isSpin || !Bind()) return;
        isSpin = true;
        Spin().Forget();
    }

    public void ChangeAutoMod()
    {
        isAutoPlay = !isAutoPlay;
    }

    public void ChangeLevelMod(string i)
    {
        if(isSpin) return;
        levelCounting = Convert.ToByte(i);
        betText.text = "Bet: " + betCount * levelCounting * levelCounting;
        ShowHelp();

        if(levelCounting == 1)
        {
            x2hint.SetActive(false);
            x3hint.SetActive(false);
        }
        else if(levelCounting == 2)
        {
            x2hint.SetActive(true);
            x3hint.SetActive(false);
        }
        else if(levelCounting == 3)
        {
            x2hint.SetActive(true);
            x3hint.SetActive(true);
        }
    }

    public void ChangeBetMod(string i)
    {
        if(isSpin) return;
        betCount = Convert.ToInt32(i);
        betText.text = "Bet: " + betCount * levelCounting * levelCounting;
        ShowHelp();
    }

    // The pays are the rules' and come with the player's world.
    private void ShowHelp()
    {
        if(player == null) return;
        var rules = SimulationRules.Active;
        uICasino.FillTheHelp(currentPref, rules.CasinoPays, betCount / 10 * rules.CasinoPayoutFactor(levelCounting));
    }

    private void OnReply(AEntity sender, CasinoResultEvent e)
    {
        if((CasinoVerb)e.Verb == CasinoVerb.Info)
        {
            if(isSpin) return;
            balance = e.Balance;
            limit = e.Limit;
            ShowAccount((CasinoResult)e.Result);
            return;
        }
        reply = e;
        awaiting = false;
    }

    // Sends a request and waits for its answer; false when none came.
    private async UniTask<bool> Ask(CasinoVerb verb, int choice)
    {
        awaiting = true;
        if(player == null || player.IsDisposed || !player.RequestCasino(verb, levelCounting, betCount, choice))
        {
            awaiting = false;
            return false;
        }

        float until = Time.unscaledTime + ReplySeconds;
        while(awaiting && Time.unscaledTime < until)
            await UniTask.Delay(20, cancellationToken: _cts.Token);

        bool answered = !awaiting;
        awaiting = false;
        if(!answered) return false;
        balance = reply.Balance;
        limit = reply.Limit;
        return true;
    }

    private void ShowAccount(CasinoResult result)
    {
        costText.text = result switch
        {
            CasinoResult.Ok => $"Account: {balance}  Max win: {limit}",
            CasinoResult.Closed => "The casino is closed",
            CasinoResult.Busy => "Too many requests",
            CasinoResult.Dead => "The body is dead",
            CasinoResult.NoPost => "No trading post here",
            CasinoResult.BadRequest => "Bad bet",
            CasinoResult.NoMoney => $"Account: {balance}  Not enough money",
            CasinoResult.HouseEmpty => "The house has nothing to pay",
            CasinoResult.NoGamble => "No double here",
            _ => "Not ready",
        };
    }

    private void ClearPaint()
    {
        for(int i = 1; i < heightCasino; i++)
            for(int j = 0; j < lengthCasino; j++)
            {
                slotsSprites[i, j].color = Color.white;
                slotsPainted[i, j] = false;
            }
    }

    private void Finish()
    {
        ClearPaint();
        isSpin = false;
    }

    private async UniTaskVoid Spin()
    {
        ClearPaint();
        if(!await Ask(CasinoVerb.Spin, 0))
        {
            isSpin = false;
            return;
        }

        var result = (CasinoResult)reply.Result;
        byte[] rolled = reply.Grids;
        long won = reply.Win;
        bool canGamble = reply.CanGamble;
        int grids = rolled != null ? rolled.Length / SlotMachine.CellsPerGrid : 0;
        if(result != CasinoResult.Ok || grids == 0)
        {
            if(result != CasinoResult.Busy) isAutoPlay = false;
            ShowAccount(result);
            isSpin = false;
            return;
        }

        calculateWin ??= new CalculateWin(SimulationRules.Active.CasinoPays, PaintSlot);
        winText.text = "Win: 0";
        // The grids after the first are the free games.
        for(int g = 0; g < grids; g++)
        {
            if(g > 0)
            {
                bonusGames.SetActive(true);
                bonusText.text = $"x{grids - g}";
                await UniTask.Delay(1000, cancellationToken: _cts.Token);
                ClearPaint();
            }
            await Reels(rolled, g * SlotMachine.CellsPerGrid);
            calculateWin.Calculate(slots, levelCounting, betCount, true);
            calculateWin.CheckBonusGames(slots);
        }

        if(grids > 1)
        {
            await UniTask.Delay(1000, cancellationToken: _cts.Token);
            bonusGames.SetActive(false);
        }

        winText.text = "Win: " + won;
        ShowAccount(result);
        if(won > 0 && canGamble) Gamble().Forget();
        else Finish();
    }

    private bool agree, disagree;
    private async UniTaskVoid Gamble()
    {
        gamble.SetActive(true);
        var value = 1f;
        _ = LMotion.Create(1f, 0f, 3f).Bind(x => value = x);
        agree = false;
        disagree = false;

        while(value > 0.01f && !agree && !disagree)
        {
            float alpha = ((int)(value * 10)) % 2 == 1 ? 0f : 1f;
            for(int i = 1; i < heightCasino; i++)
                for(int j = 0; j < lengthCasino; j++)
                    if(slotsPainted[i, j]) slotsSprites[i, j].color = new Color(slotsSprites[i, j].color.r, slotsSprites[i, j].color.g, slotsSprites[i, j].color.b, alpha);

            gambleImage.fillAmount = value;
            await UniTask.Delay(10, cancellationToken: _cts.Token);
        }
        gamble.SetActive(false);

        // The win is already on the account: without a yes there is nothing left to do.
        if(agree) await CardGame();
        Finish();
    }

    public void Agree()
    {
        agree = true;
    }

    public void DisAgree()
    {
        disagree = true;
    }

    private int answer;
    private async UniTask CardGame()
    {
        cardGame.SetActive(true);

        while(true)
        {
            hiddenImage.sprite = defaultVariant;
            await UniTask.Delay(200, cancellationToken: _cts.Token);

            var value = 1f;
            _ = LMotion.Create(1f, 0f, 3f).Bind(x => value = x);
            answer = 0;
            while(value > 0.01f && answer == 0)
            {
                gambleGameImage.fillAmount = value;
                await UniTask.Delay(10, cancellationToken: _cts.Token);
            }

            if(answer == 0 || !await Ask(CasinoVerb.Gamble, answer)) break;
            var result = (CasinoResult)reply.Result;
            if(result != CasinoResult.Ok)
            {
                ShowAccount(result);
                break;
            }

            hiddenImage.sprite = reply.Card == 1 ? variant1 : variant2;
            winText.text = "Win: " + reply.Win;
            ShowAccount(result);
            await UniTask.Delay(200, cancellationToken: _cts.Token);
            if(reply.Win <= 0 || !reply.CanGamble) break;
        }

        await UniTask.Delay(1000, cancellationToken: _cts.Token);
        cardGame.SetActive(false);
    }

    public void Variant1()
    {
        answer = 1;
    }

    public void Variant2()
    {
        answer = 2;
    }

    // Spins the reels and lets the last three rows that spin in be the rolled grid.
    private async UniTask Reels(byte[] rolled, int from)
    {
        int spins = Math.Max((int)countOfSpins, heightCasino - 1);
        for(int k = 0; k < spins; k++)
        {
            int row = spins - k;
            for(byte i = 0; i < lengthCasino; i++)
            {
                slots[0, i] = row < heightCasino
                    ? Math.Min((int)rolled[from + (row - 1) * lengthCasino + i], currentPref.slotCells.Length - 1)
                    : RavineRandom.RangeInt(0, currentPref.slotCells.Length);
                slotsSprites[0, i].sprite = currentPref.slotCells[slots[0, i]].sprite;
            }

            byte currentDistance = 0;
            while(currentDistance < distance)
            {
                for(byte i = 0; i < heightCasino; i++)
                {
                    slotsLinesTransforms[i].anchoredPosition += animationSpeed * Vector2.down;
                }
                await UniTask.Delay(10, cancellationToken: _cts.Token);
                currentDistance += animationSpeed;
            }

            slotsLinesTransforms[heightCasino - 1].anchoredPosition = new Vector2(0,300);

            (slotsLinesTransforms[0], slotsLinesTransforms[3]) = (slotsLinesTransforms[3], slotsLinesTransforms[0]);
            (slotsLinesTransforms[1], slotsLinesTransforms[3]) = (slotsLinesTransforms[3], slotsLinesTransforms[1]);
            (slotsLinesTransforms[3], slotsLinesTransforms[2]) = (slotsLinesTransforms[2], slotsLinesTransforms[3]);

            int[,] newSlots = new int[heightCasino, lengthCasino];
            Image[,] newSlotsSprites = new Image[heightCasino, lengthCasino];

            for(byte i = 0; i < heightCasino; i++)
            {
                for(byte j = 0; j < lengthCasino; j++)
                {
                    if(i == 0)
                    {
                        newSlots[0, j] = slots[heightCasino - 1, j];
                        newSlotsSprites[0, j] = slotsSprites[heightCasino - 1, j];
                    }
                    else
                    {
                        newSlots[i, j] = slots[i - 1, j];
                        newSlotsSprites[i, j] = slotsSprites[i - 1, j];
                    }
                }
            }

            slots = newSlots;
            slotsSprites = newSlotsSprites;
        }
    }

    private void OnDestroy() {
        _cts.Cancel();
        bus?.Unsubscribe<CasinoResultEvent>(OnReply);
    }
}

[Serializable]
public struct SlotLine
{
    public GameObject line;
    public GameObject[] slots;
}
