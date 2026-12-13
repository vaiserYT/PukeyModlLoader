-- Reconcile mod-owned windows with native UMG controls on the game thread.
local dir=assert(os.getenv("PUKEY_HOOKS"))
local replace=dofile(dir.."/../../adapters/UE4SS/PukeyBridge/Scripts/content.lua")
local snapshot,input=dir.."/ui.tsv",dir.."/ui.in"
local windows,queue,revision={},{},nil
local function valid(o) return o and o:IsValid() end
local function vec(x,y) return {X=x,Y=y} end
local function rgba(r,g,b,a) return {R=r,G=g,B=b,A=a or 1} end
local white,pink,muted=rgba(1,.96,.98),rgba(.98,.04,.21),rgba(.86,.69,.78)
local function clip(s,n)
    if (utf8.len(s) or 0)>n then return s:sub(1,utf8.offset(s,n)-1).."..." end
    return s
end
local function send(id,index,value)
    if #queue<128 then queue[#queue+1]=id.."\t"..index.."\t"..value end
end
local function flush()
    if #queue==0 then return end
    local f=io.open(input..".tmp","wb")
    if not f then return end
    f:write(table.concat(queue,"\n"));f:close()
    if os.rename(input..".tmp",input) then queue={} end
end
local function remove(w)
    if valid(w.panel) then w.panel:RemoveFromParent() end
    w.panel=nil;w.events=nil;w.updates=nil;w.host=nil
end
local function read()
    local f=io.open(snapshot,"r")
    if not f then return end
    local serial=f:read("*l")
    if serial==revision then f:close();return end
    local nextSet,current={}
    for line in f:lines() do
        local fields={}
        for field in (line.."\t"):gmatch("(.-)\t") do fields[#fields+1]=field end
        if fields[1]=="window" then
            current={header=fields,rows={}}
            nextSet[fields[2]]=current
        elseif current then current.rows[#current.rows+1]=fields end
    end
    f:close()
    for id,w in pairs(windows) do
        local nextWindow=nextSet[id]
        if nextWindow and #nextWindow.rows==#w.rows and w.header[6]==nextWindow.header[6] then
            w.rows=nextWindow.rows
            nextSet[id]=w
        else remove(w) end
    end
    revision=serial;windows=nextSet
end

local function build(w,host,state)
    local h=w.header
    local id,anchor,x,y,width=h[2],h[4],tonumber(h[5]),tonumber(h[6]),tonumber(h[7])
    local tree=host.WidgetTree
    local function create(kind)
        return StaticConstructObject(StaticFindObject("/Script/UMG."..kind),tree)
    end
    local panel=create("CanvasPanel")
    w.panel=panel;w.host=host;w.events={};w.updates={}
    panel:SetVisibility(4)
    local function place(v,left,top,size,height,z)
        local s=panel:AddChildToCanvas(v)
        s:SetPosition(vec(left,top));s:SetSize(vec(size,height));s:SetZOrder(z or 2)
        return s
    end
    local function rect(left,top,size,height,color,z)
        local v=create("Image");v:SetVisibility(3);v:SetColorAndOpacity(color)
        return place(v,left,top,size,height,z)
    end
    local function tint(t,color) t:SetColorAndOpacity({SpecifiedColor=color,ColorUseRule=0}) end
    local function text(value,top,color,scale)
        local t=create("TextBlock")
        if valid(state.label) then t:SetFont(state.label.Font) end
        t:SetText(FText(value));t:SetVisibility(3);tint(t,color)
        t:SetRenderTransformPivot(vec(0,0));t:SetRenderScale(vec(scale,scale))
        place(t,20,top,math.floor((width-40)/scale),54)
        return t
    end
    local top=14
    local max=math.floor((width-40)/13)
    if h[8]~="" then
        text(clip(h[8],math.floor((width-40)/18)),top,white,.97)
        top=top+53
        rect(20,top-5,width-40,2,rgba(.42,.024,.09),1)
        top=top+10
    end
    local function control(i,r)
        local kind,label=r[1],clip(r[2],max)
        if kind=="text" then
            local t=text("",top,muted,.72)
            top=top+41
            return function(v) t:SetText(FText(clip(v,max))) end
        elseif kind=="image" then
            local height=tonumber(r[4])
            local v=create("Image");v:SetVisibility(3)
            local size=math.min(width-40,height)
            place(v,(width-size)/2,top,size,height)
            top=top+height+10
            return function(name)
                replace(v,"Texture|"..name.."|0|")
                print("[Pukey] Image applied "..name.."\n")
            end
        elseif kind=="button" or kind=="toggle" then
            local b=create("Button")
            if valid(state.styleSource) then b:SetStyle(state.styleSource["Button Style"]) end
            local t=create("TextBlock")
            if valid(state.label) then t:SetFont(state.label.Font) end
            t:SetVisibility(3);t:SetRenderScale(vec(.78,.78))
            local slot=b:AddChild(t);slot:SetHorizontalAlignment(2);slot:SetVerticalAlignment(2)
            place(b,20,top,width-40,52)
            top=top+62
            local signals=create("VerticalBox");signals:SetVisibility(1)
            place(signals,0,0,1,1)
            local token
            local function arm()
                if not valid(token) then
                    token=create("Spacer")
                    b.OnClicked:Add(token,FName("RemoveFromParent"))
                end
                signals:AddChildToVerticalBox(token)
            end
            arm()
            local hot,on
            w.events[i]=function()
                if not valid(b) or not valid(signals) then return end
                local hover=b:IsHovered() or b:HasKeyboardFocus()
                if hot~=hover then tint(t,hover and white or pink);hot=hover end
                if signals:GetChildrenCount()==0 then
                    arm()
                    if kind=="toggle" then on=not on;send(id,i,on and "1" or "0")
                    else send(id,i,"click") end
                end
            end
            return function(v)
                on=v=="1"
                local caption=kind=="toggle" and (clip(label,max-8)..(on and "   ON" or "   OFF")) or clip(v,max-3)
                t:SetText(FText(caption))
            end
        elseif kind=="progress" then
            local t=text("",top,muted,.65)
            rect(20,top+34,width-40,7,rgba(.15,.06,.11),1)
            local bar=rect(20,top+34,width-40,7,pink,2)
            top=top+55
            return function(v)
                local n=tonumber(v)
                t:SetText(FText(clip(label,max-6)..("   %.0f%%"):format(n*100)))
                bar:SetSize(vec((width-40)*n,7))
            end
        elseif kind=="slider" then
            local t=text("",top,muted,.68)
            local slider=create("Slider")
            local low,high=tonumber(r[4]),tonumber(r[5])
            slider:SetSliderHandleColor(pink);slider:SetSliderBarColor(muted)
            place(slider,20,top+29,width-40,32)
            top=top+70
            local last,delay
            local function caption(n) t:SetText(FText(clip(label,max-7)..("   %.2f"):format(n))) end
            w.events[i]=function()
                if not valid(slider) then return end
                local n=slider:GetValue()
                if n~=last then
                    last=n;delay=4;caption(low+(high-low)*n)
                elseif delay then
                    delay=delay-1
                    if delay<=0 then
                        send(id,i,("%.9g"):format(low+(high-low)*n))
                        delay=nil
                    end
                end
            end
            return function(v)
                if delay then return end
                slider:SetValue((tonumber(v)-low)/(high-low))
                last=slider:GetValue();caption(tonumber(v))
            end
        end
    end
    for i,r in ipairs(w.rows) do w.updates[i]={apply=control(i,r)} end
    local height=top+8
    rect(0,0,width,height,rgba(.018,.009,.022,.96),0)
    rect(0,0,width,4,pink,1)
    local ax=anchor=="Center" and .5 or (anchor:find("Right") and 1 or 0)
    local ay=anchor=="Center" and .5 or (anchor:find("Bottom") and 1 or 0)
    local slot=tree.RootWidget:AddChildToCanvas(panel)
    slot:SetAnchors({Minimum=vec(ax,ay),Maximum=vec(ax,ay)})
    slot:SetAlignment(vec(ax,ay));slot:SetSize(vec(width,height))
    slot:SetPosition(vec(ax==1 and -x or x,ay==1 and -y or y));slot:SetZOrder(24)
end

local function sync(w,state,poll)
    local title=w.header[3]=="WB_Title_C"
    if w.panel and (not valid(w.host) or not valid(w.panel) or (title and w.host~=state.title)) then remove(w) end
    if not w.panel then
        if not poll or w.failed or (title and not state.visible) then return end
        local host=state.title
        if not title then
            if os.time()<(w.nextCheck or 0) then return end
            w.nextCheck=os.time()+1
            host=FindFirstOf(w.header[3])
        end
        if not valid(host) then return end
        assert(host:IsA("/Script/UMG.UserWidget"),"Expected UserWidget host")
        local tree=host.WidgetTree
        if not valid(tree) or not valid(tree.RootWidget) then return end
        assert(tree.RootWidget:IsA("/Script/UMG.CanvasPanel"),"Expected CanvasPanel root")
        build(w,host,state)
    end
    local visible=not title or state.visible
    local visibility=visible and 4 or 1
    if w.panel:GetVisibility()~=visibility then w.panel:SetVisibility(visibility) end
    if not visible then return end
    for i,u in ipairs(w.updates) do
        local value=w.rows[i][3]
        if value~=u.last then
            u.last=value
            local ok,message=pcall(u.apply,value)
            if not ok then print("[Pukey] Display: "..tostring(message).."\n") end
        end
    end
    for _,event in pairs(w.events) do event() end
end
return function(state,poll)
    if poll then read() end
    for _,w in pairs(windows) do
        local ok,message=pcall(sync,w,state,poll)
        if not ok then
            print("[Pukey] Window: "..tostring(message).."\n")
            remove(w);w.failed=true
        end
    end
    flush()
end
