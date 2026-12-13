-- Pukey Modloader. All visual controls belong to the existing title widget tree.
local dir = assert(os.getenv("PUKEY_HOOKS"))
local request, snapshot = dir.."/menu.in", dir.."/menu.tsv"
local function send(action,id)
    local f = io.open(request..".tmp","wb")
    if not f then return end
    f:write(action.."\t"..(id or "")); f:close()
    os.rename(request..".tmp",request)
end

local function valid(v) return v and v:IsValid() end
local function child(parent,name)
    for i=0,parent:GetChildrenCount()-1 do
        local widget=parent:GetChildAt(i)
        if widget:GetFName():ToString()==name then return widget end
    end
end
local function vec(x,y) return {X=x,Y=y} end
local function rgb(r,g,b,a) return {R=r,G=g,B=b,A=a or 1} end
local white=rgb(1,0.96,0.98)
local pink=rgb(0.94,0,0.085)
local rose=rgb(1,0.27,0.48)
local muted=rgb(0.66,0.54,0.63)
local function tint(text,c)
    text:SetColorAndOpacity({SpecifiedColor=c,ColorUseRule=0})
end
local function clip(s,n)
    if utf8.len(s) and utf8.len(s)>n then return s:sub(1,utf8.offset(s,n)-1).."..." end
    return s
end

local function attach(title,state)
    local tree=title.WidgetTree
    local root=tree.RootWidget
    local list=assert(child(root,"VerticalBox_0"))
    local settings=assert(child(list,"Button_Setting"))
    local exit=assert(child(list,"Button_Exit"))
    local original=settings.WidgetTree.RootWidget:GetChildAt(0)
    local label=original:GetChildAt(0)
    state.title=title
    -- UINav swaps the live button's Normal and Hovered brushes for keyboard
    -- navigation. Only the blueprint's Button Style is a stable template.
    state.styleSource=settings
    state.label=label
    local function create(kind)
        return StaticConstructObject(StaticFindObject("/Script/UMG."..kind),tree)
    end
    local function place(parent,v,x,y,w,h,z)
        local slot=parent:AddChildToCanvas(v)
        slot:SetAnchors({Minimum=vec(.5,.5),Maximum=vec(.5,.5)})
        slot:SetSize(vec(w,h)); slot:SetPosition(vec(x,y));slot:SetZOrder(z or 0)
        return slot
    end
    local function text(value,color)
        local t=create("TextBlock")
        t:SetFont(label.Font);t:SetText(FText(value));t:SetVisibility(3);tint(t,color)
        return t
    end
    local function line(parent,value,x,y,scale,color)
        local t=text(value,color or white)
        t:SetRenderTransformPivot(vec(0,0));t:SetRenderScale(vec(scale,scale))
        place(parent,t,x,y,1400,56,2):SetAutoSize(true)
        return t
    end
    local function rect(parent,x,y,w,h,color)
        local v=create("Image")
        v:SetColorAndOpacity(color);v:SetVisibility(0)
        place(parent,v,x,y,w,h,0)
        return v
    end
    local function makeButton(name,events,onClick,small)
        local nav,b,t
        if small then
            b=create("Button")
            b:SetStyle(settings["Button Style"])
            t=text(name,pink)
            t:SetRenderScale(vec(.83,.83))
            local s=b:AddChild(t)
            s:SetHorizontalAlignment(2);s:SetVerticalAlignment(2)
        else
            local lib=StaticFindObject("/Script/UMG.Default__WidgetBlueprintLibrary")
            nav=lib:Create(title,settings:GetClass(),title:GetOwningPlayer())
            b=nav.WidgetTree.RootWidget:GetChildAt(0)
            t=b:GetChildAt(0)
            t:SetText(FText(name))
        end
        -- UButton.OnClicked is a dynamic multicast delegate. A zero-size
        -- sentinel converts it to an event we can consume on the next UI tick.
        local signals=create("VerticalBox")
        signals:SetVisibility(1)
        local token=create("Spacer")
        signals:AddChildToVerticalBox(token)
        b.OnClicked:Add(token,FName("RemoveFromParent"))
        local hovered=false
        events[#events+1]=function()
            if not valid(b) or not valid(signals) then return false end
            local hot=b:IsHovered() or b:HasKeyboardFocus()
            if nav then hot=hot or nav:IsBeingNavigated() end
            if hovered~=hot then
                hovered=hot
                tint(t,hot and white or pink)
            end
            if signals:GetChildrenCount()==0 then
                if not valid(token) then
                    token=create("Spacer")
                    b.OnClicked:Add(token,FName("RemoveFromParent"))
                end
                signals:AddChildToVerticalBox(token)
                onClick()
                return true
            end
            return false
        end
        return nav or b,signals
    end

    local titleEvents,actions={},{}
    local page,revision,rows,note=1,nil,{},""
    local buttons,showActions,actionPage={},false,1
    local panel,confirm,waiting
    local render
    local function dismiss(leaving)
        if valid(panel) then panel:RemoveFromParent() end
        panel=nil; actions={}; confirm=nil; waiting=nil
        if not leaving then
            -- A panel button can take keyboard focus while UINav still
            -- remembers the selected title entry. Resume at that entry.
            local current=title.CurrentComponent
            local target=valid(current) and current.NavButton
            if valid(target) and not target:HasKeyboardFocus() then target:SetFocus() end
            send("back")
        end
    end
    local function ask(op,id)
        if waiting then return end
        waiting=os.time()
        send(op,id)
    end
    local function open() page=1; actionPage=1; showActions=false; ask("open") end

    render=function()
        if valid(panel) then panel:RemoveFromParent() end
        panel=create("CanvasPanel")
        actions={}
        place(root,panel,-540,-337,1080,674,40)
        rect(panel,-3000,-2000,6000,4000,rgb(.003,.001,.005,.82))
        rect(panel,-540,-337,1080,674,rgb(.24,.11,.18))
        rect(panel,-538,-335,1076,670,rgb(.014,.008,.018))
        rect(panel,-537,-334,1074,111,rgb(.033,.012,.027))
        rect(panel,-503,-223,1006,2,rgb(.24,.027,.085))
        local function button(name,x,y,width,fn)
            local b,signals=makeButton(name,actions,fn,true)
            place(panel,signals,0,0,1,1,1)
            place(panel,b,x,y,width,54,3)
            return b
        end
        if #buttons==0 then showActions=false end
        line(panel,showActions and "Mod actions" or "Mods",-500,-320,1.65,white)
        if showActions then
            button("Refresh",308,-304,192,function() ask("refresh") end)
            local pages=math.ceil(#buttons/4)
            actionPage=math.min(actionPage,pages)
            for i=1,4 do
                local a=buttons[(actionPage-1)*4+i]
                if not a then break end
                local y=-202+(i-1)*99
                rect(panel,-503,y,1006,88,rgb(.034,.019,.032))
                line(panel,clip(a[3],26),-482,y+5,.83)
                line(panel,clip(a[2]:match("^([^:]+)") or a[2],34),-482,y+46,.58,muted)
                line(panel,clip(a[5],20),-95,y+23,.72,rose)
                button(clip(a[4],17),190,y+17,289,function() ask("press",a[2]) end)
            end
            line(panel,clip(note,90),-498,202,.63,muted)
            if pages>1 then
                button("Previous",-500,258,160,function() actionPage=math.max(1,actionPage-1);render() end)
                line(panel,actionPage.." / "..pages,-310,268,.74)
                button("Next",-200,258,130,function() actionPage=math.min(actionPage+1,pages);render() end)
            end
            button("Back",310,258,190,function() showActions=false;render() end)
            return
        end
        if confirm then
            local q=confirm
            line(panel,clip(q.name,40),-486,-140,1.2,rose)
            line(panel,q.op=="remove" and "Move this mod to Reflux/Removed? Your settings will be kept."
                or "Allow this code to run with your permissions? Only enable mods you trust.",-486,-52,.84)
            button("Cancel",-230,86,200,function() confirm=nil;render() end)
            button(q.op=="remove" and "Remove" or "Trust & enable",5,86,230,function()
                confirm=nil;ask(q.op,q.id)
            end)
            return
        end
        local active=0
        for _,r in ipairs(rows) do if r[7]=="active" then active=active+1 end end
        line(panel,active.." active    /    "..#rows.." installed",-345,-294,.74,muted)
        button("Refresh",130,-304,164,function() ask("refresh") end)
        if #buttons>0 then
            button("Actions",-48,-304,164,function() showActions=true;ask("refresh") end)
        end
        button("+  Add mod",308,-304,192,function() ask("add") end)
        local pages=math.max(1,math.ceil(#rows/4))
        page=math.min(page,pages)
        if #rows==0 then line(panel,"No mods installed. Choose Add mod to get started.",-312,-36,.86,muted) end
        for i=1,4 do
            local r=rows[(page-1)*4+i]
            if not r then break end
            local y=-202+(i-1)*99
            rect(panel,-503,y,1006,88,rgb(.034,.019,.032))
            line(panel,clip(r[2],28),-482,y+4,.88)
            line(panel,clip(r[1].."   /   "..r[3],40),-482,y+46,.58,muted)
            line(panel,r[4],-30,y+24,.69,r[7]=="active" and rose or muted)
            button(r[5],176,y+17,146,function()
                if r[5]=="Enable" and r[6]=="ask" then
                    confirm={op="trust",id=r[1],name=r[2]};render()
                else ask(r[5]:lower(),r[1]) end
            end)
            button("Remove",333,y+17,146,function()
                confirm={op="remove",id=r[1],name=r[2]};render()
            end)
        end
        line(panel,clip(note,94),-498,202,.63,muted)
        if pages>1 then
            button("Previous",-500,258,160,function() page=math.max(1,page-1);render() end)
            line(panel,page.." / "..pages,-310,268,.74)
            button("Next",-200,258,130,function() page=math.min(page+1,pages);render() end)
        end
        button("Back",310,258,190,dismiss)
    end

    local function readState()
        local f=io.open(snapshot,"r")
        if not f then return end
        local header=f:read("*l") or ""
        local serial,message=header:match("^(%d+)\t(.*)$")
        if not serial or revision==serial then f:close();return end
        revision=serial;note=message;rows={};buttons={};waiting=nil
        for l in f:lines() do
            local entry={}
            for field in (l.."\t"):gmatch("(.-)\t") do entry[#entry+1]=field end
            if #entry==7 then rows[#rows+1]=entry end
            if #entry==5 and entry[1]=="@button" then buttons[#buttons+1]=entry end
        end
        f:close()
        render()
    end

    local gameVersion=assert(child(root,"Version"))
    local version=text("Punkey Modloader V."..(os.getenv("PUKEY_VERSION") or "0.0.2"),white)
    version:SetFont(gameVersion.Font)
    local vs=place(root,version,150,-191,400,42,1)
    vs:SetAnchors({Minimum=vec(0,1),Maximum=vec(0,1)})
    vs:SetAutoSize(true)
    local mods,signals=makeButton("Mods",titleEvents,open,false)
    place(root,signals,0,0,1,1)
    local box=mods
    local function add(v)
        list:AddChildToVerticalBox(v):SetPadding({Left=0,Top=8,Right=0,Bottom=2})
    end
    -- AddChild appends at runtime. Keep the same stock widgets, delegates and order.
    list:RemoveChild(settings);list:RemoveChild(exit)
    add(box);add(settings);add(exit)
    local mb=mods.WidgetTree.RootWidget
    mb:SetWidthOverride(400);mb:SetHeightOverride(70)
    local btn=mb:GetChildAt(0)
    btn:SetStyle(settings["Button Style"])
    local mt=btn:GetChildAt(0)
    mt:SetText(FText("Mods"));mt:SetFont(label.Font);tint(mt,pink)
    -- WB_Title animates individual widgets in FadeInV2 and FadeOut. Its
    -- root stays visible throughout the exit movie. Follow the live tracks.
    local HIDDEN, NO_HIT_TEST, CHILDREN_ONLY = 2, 3, 4
    local active=false
    -- Reattaching a title widget can leave its brushes reversed after it
    -- loses selection. Check on navigation changes, never during a press.
    local lastSelection
    local function restoreIdle(b)
        if b:IsHovered() or b:HasKeyboardFocus() or b:IsPressed() then return end
        local style=settings["Button Style"]
        local normal=b.WidgetStyle.Normal.ResourceObject
        local hovered=style.Hovered.ResourceObject
        if valid(normal) and valid(hovered) and normal:GetAddress()==hovered:GetAddress() then
            b:SetStyle(style)
        end
    end
    local function syncSelection()
        local selected=mods:IsBeingNavigated() and mods or settings:IsBeingNavigated() and settings or false
        if selected==lastSelection then return end
        lastSelection=selected
        if selected~=settings then restoreIdle(original) end
        if selected~=mods then restoreIdle(btn) end
    end
    local function follow(source,target,visibility)
        local opacity=source:IsVisible() and source:GetRenderOpacity() or 0
        if opacity<=0 then visibility=HIDDEN end -- preserve the layout during the fade
        if target:GetRenderOpacity()~=opacity then target:SetRenderOpacity(opacity) end
        if target:GetVisibility()~=visibility then target:SetVisibility(visibility) end
        return opacity
    end
    local function syncTitle()
        -- Start Quit switches the entire title to HitTestInvisible before fading.
        local interactive=title:IsVisible() and title:GetVisibility()~=NO_HIT_TEST
        local alpha=follow(settings,box,interactive and CHILDREN_ONLY or NO_HIT_TEST)
        follow(gameVersion,version,NO_HIT_TEST)
        local ready=interactive and alpha>0
        if ready~=active then
            active=ready
            lastSelection=nil
            if not active then dismiss(true) end
            send(active and "title" or "leave")
        end
        return active
    end
    syncTitle()
    print("[Pukey] Attached Mods to WB_Title\n")
    return function(stop,toggle)
        if stop or not valid(title) or not valid(box) or not valid(settings) or not valid(gameVersion) then
            if valid(panel) then panel:RemoveFromParent() end
            if valid(box) then box:RemoveFromParent() end
            if valid(version) then version:RemoveFromParent() end
            if valid(signals) then signals:RemoveFromParent() end
            if active then send("leave") end
            return false
        end
        if not syncTitle() then return true end
        if toggle then if panel then dismiss() else open() end end
        if waiting then
            readState()
            if waiting and os.time()-waiting>60 then waiting=nil end
        end
        if panel then lastSelection=nil else syncSelection() end
        for _,event in ipairs(panel and actions or titleEvents) do if event() then break end end
        state.visible=not panel
        return true
    end
end

local tick,check=nil,0
return function(stop,toggle,state)
    state.visible=false
    if tick then
        if not tick(stop,toggle) then tick=nil;state.title=nil;state.label=nil;state.styleSource=nil end
    elseif not stop and os.time()>=check then
        check=os.time()+1
        local w=FindFirstOf("WB_Title_C")
        if valid(w) and valid(w.WidgetTree) and valid(w.WidgetTree.RootWidget) and child(w.WidgetTree.RootWidget,"VerticalBox_0") then
            tick=attach(w,state)
        end
    end
end
