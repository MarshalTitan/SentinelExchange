using System.Numerics;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Game.Text.SeStringHandling;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Game.Event;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using NativeObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace SentinelExchange;

// Session authority is transient. Only the persisted receipt survives a reload.
internal sealed partial class Feature
{
    private sealed class MaterialSession(Guid id)
    {
        internal readonly Guid Id=id;
        internal ulong Actor;
        internal bool Interacted, Selected, Submenu;
        internal ushort Window, Prompt;
        internal long Settle, ConfirmUntil;
        internal int Row=-1;
    }
    private MaterialSession? materialSession;
    private bool Visible(string name)=>gui?.GetAddonByName(name).IsVisible==true;
    private bool BlockedShop() => Visible("SelectYesno") || Visible("InputNumeric") || Visible("Talk") ||
        Visible("ShopExchangeItemDialog") || Visible("ShopExchangeCurrencyDialog") ||
        Visible("InclusionShop") || Visible("ContentsFinderConfirm") || Visible("CollectablesShop");

    private IGameObject? SellerAt(Receipt r)
    {
        if(client?.TerritoryType!=r.Territory || objects?.LocalPlayer is not {} me ||
            !db.Sellers.TryGetValue(r.Shop,out var sellers))return null;
        IGameObject? found=null;
        foreach(var npc in objects)
        {
            if(npc.ObjectKind!=ObjectKind.EventNpc || npc.BaseId!=r.Npc || npc.Address==0 ||
                Vector3.DistanceSquared(me.Position,npc.Position)>16)continue;
            if(!sellers.Any(s=>s.Npc==r.Npc && s.Territory==r.Territory && s.Fixed &&
                Vector3.DistanceSquared(s.World,npc.Position)<=25))continue;
            if(found!=null)return null;
            found=npc;
        }
        return found;
    }

    private unsafe bool OpenMaterial(Receipt r,long now)
    {
        pendingInfo="Checking the exact merchant and visible gil price.";
        if(materialSession is not {} session || session.Id!=r.Id || session.Settle>now ||
            r.Issued || r.Status!="Accepted" || gui==null || BlockedShop() || SellerAt(r) is not {} npc ||
            !db.Entrances.TryGetValue((r.Npc,r.Shop),out var entrance))return false;
        var actor=(NativeObject*)npc.Address;
        if(!session.Interacted)
        {
            if(Visible("Shop") || Visible("SelectString") || Visible("SelectIconString") || !npc.IsTargetable)return false;
            var target=TargetSystem.Instance();
            if(target==null)return false;
            session.Actor=npc.GameObjectId;
            session.Interacted=true;
            session.Settle=now+750;
            target->SetHardTarget(actor);
            target->InteractWithObject(actor,true);
            return false;
        }
        if(session.Actor!=npc.GameObjectId)return false;
        if(Visible("Shop"))return true;
        bool text=Visible("SelectString");
        if(text==Visible("SelectIconString"))return false;
        var addon=gui.GetAddonByName<AtkUnitBase>(text?"SelectString":"SelectIconString");
        if(addon==null || !addon->IsReady || !addon->IsVisible)return false;
        var selector=EventHandlerSelector.Instance();
        if(!session.Selected && selector!=null && selector->Target==actor && selector->AddonId==addon->Id &&
            selector->OptionsCount is >0 and <=32)
        {
            int selected=-1;
            for(int i=0;i<selector->OptionsCount;i++)
            {
                var option=selector->Options[i];
                if(option.Handler==null || option.Handler->GetEventId().Id!=entrance)continue;
                if(selected>=0 || option.GlobalIndex<0 || option.GlobalIndex>=selector->OptionsCount)return false;
                selected=option.GlobalIndex;
            }
            var events=EventFramework.Instance();
            if(selected>=0 && events!=null)
            {
                session.Selected=true;
                session.Settle=now+750;
                events->InteractWithHandlerFromSelector(selected);
            }
            return false;
        }
        // TopicSelect may hide locked sections. Match the unique localized entry rather than a sheet offset.
        if(!text || session.Submenu || entrance==r.Shop || !ActiveVendor(r.Npc,entrance,entrance))return false;
        var menu=(AddonSelectString*)addon;
        var popup=&menu->PopupMenu;
        if(popup->EntryCount is <1 or >32 || popup->EntryNames==null || popup->List==null ||
            popup->List->GetItemCount()!=popup->EntryCount)return false;
        string expected=db.ByKey[r.Offer].Store.Trim();
        int index=-1;
        for(int i=0;i<popup->EntryCount;i++)
        {
            var entry=popup->EntryNames[i].Value;
            if(entry==null || SeString.Parse(entry).TextValue.Trim()!=expected)continue;
            if(index>=0 || popup->List->GetItemDisabledState(i))return false;
            index=i;
        }
        if(index>=0)
        {
            session.Submenu=true;
            session.Settle=now+750;
            addon->FireCallbackInt(index);
        }
        return false;
    }

    private unsafe bool BoundShop(Receipt r,ShopEventHandler* shop,AddonShop* window)
    {
        return materialSession is {} s && s.Id==r.Id && s.Interacted && window->Id!=0 &&
            (s.Window==0 || s.Window==window->Id) && shop->EventGameObject!=null &&
            shop->EventGameObject->BaseId==r.Npc && SellerAt(r) is {} npc &&
            npc.GameObjectId==s.Actor && npc.Address==(nint)shop->EventGameObject &&
            shop->GetEventId().Id==r.Shop;
    }

    private unsafe void CheckMaterialPrompt(Receipt r,long now)
    {
        if(materialSession is not {} s || s.Id!=r.Id || !lease.IsHeld || !r.Issued ||
            s.Prompt==0 || now>s.ConfirmUntil || gui==null || !Visible("SelectYesno"))return;
        var dialog=gui.GetAddonByName<AddonSelectYesno>("SelectYesno");
        var window=gui.GetAddonByName<AddonShop>("Shop");
        var agent=AgentShop.Instance();
        var bridge=ShopEventHandler.AgentProxy.Instance();
        if(dialog==null || dialog->Id!=s.Prompt || !dialog->IsReady || !dialog->IsFullyLoaded() ||
            window==null || !window->IsVisible || window->Id!=s.Window || agent==null ||
            bridge==null || bridge->AddonId!=s.Window || bridge->Handler==null)return;
        s.Prompt=0;
        var shop=bridge->Handler;
        if(shop->VirtualTable!=ShopEventHandler.StaticVirtualTablePointer || !BoundShop(r,shop,window) ||
            (dialog->ParentId!=s.Window && dialog->HostId!=s.Window && dialog->BlockedParentId!=s.Window &&
             agent->DialogAddonId!=dialog->Id) ||
            shop->TransactionType!=1 || shop->CurrentMode!=1 || shop->BuybackTabActive ||
            shop->WaitingForSellConfirm || shop->TransactionItemId!=r.Item || shop->TransactionItemCount!=r.Requested ||
            s.Row<0 || s.Row>=shop->ItemsCount || s.Row>=60 || shop->BuyItemIndex!=s.Row ||
            shop->Items[s.Row].ItemId!=r.Item || shop->Items[s.Row].IsHQ ||
            (long)shop->Items[s.Row].PriceBuy*r.Requested!=r.Expected ||
            dialog->YesButton==null || !dialog->YesButton->IsEnabled || dialog->NoButton==null ||
            dialog->PromptText==null || !dialog->PromptText->NodeText.ToString().Contains(db.Name(r.Item),StringComparison.CurrentCultureIgnoreCase) ||
            Book is not {} book || Policy.Check(r,db,stock,book,Ownership(r.Item))!=null)return;
        AtkValue confirm=new(){Type=AtkValueType.Int,Int=0};
        dialog->FireCallback(1,&confirm,true);
    }

    private unsafe void CloseMaterialShop(Receipt r)
    {
        // Only close a window opened for this ticket, after a verified item and wallet change.
        try
        {
            if(gui==null || materialSession is not {} s || s.Id!=r.Id || s.Window==0 ||
                !lease.IsHeld || BlockedShop() || !Visible("Shop"))return;
            var bridge=ShopEventHandler.AgentProxy.Instance();
            var window=gui.GetAddonByName<AddonShop>("Shop");
            if(window!=null && window->IsReady && window->Id==s.Window &&
                bridge!=null && bridge->AddonId==s.Window && bridge->Handler!=null &&
                bridge->Handler->VirtualTable==ShopEventHandler.StaticVirtualTablePointer &&
                BoundShop(r,bridge->Handler,window))window->Close(true);
        }
        catch { Tell("Close the vendor to continue."); }
        finally { materialSession=null; }
    }
}
