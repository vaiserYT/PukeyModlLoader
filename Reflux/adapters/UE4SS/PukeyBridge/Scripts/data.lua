-- Resolve each request afresh on the Unreal game thread. No Lua source crosses the bridge.
local dir=assert(os.getenv("PUKEY_HOOKS"))
local replace=dofile(dir.."/../../adapters/UE4SS/PukeyBridge/Scripts/content.lua")
local scene=dofile(dir.."/../../adapters/UE4SS/PukeyBridge/Scripts/scene.lua")
local input,output=dir.."/data.in",dir.."/data.out"
local capture,nextCheck=nil,0
local function captureStep()
    if not capture and os.time()>=nextCheck then
        nextCheck=os.time()+1
        local f=io.open(dir.."/../../SDK/capture.request","rb")
        if not f then return end
        f:close()
        local w=FindFirstOf("WB_Title_C")
        if not w or not w:IsValid() then return end
        capture=dofile(dir.."/../../adapters/UE4SS/PukeyBridge/Scripts/sdk.lua")
    end
    if capture and not capture() then capture=nil end
end
local function hex(s)
    return (s:gsub(".",function(c) return ("%02X"):format(c:byte()) end))
end
local function decode(s)
    assert(#s%2==0 and #s<=8192 and not s:find("[^%x]"),"Invalid argument")
    return (s:gsub("..",function(pair) return string.char(tonumber(pair,16)) end))
end

local function describe(obj)
    assert(obj:IsValid(),"No live object at this path")
    local cls=obj:GetClass()
    local props,funcs={},{}
    for depth=1,24 do
        if not cls or not cls:IsValid() then break end
        cls:ForEachProperty(function(p) props[#props+1]=p:GetFName():ToString() end)
        cls:ForEachFunction(function(f) funcs[#funcs+1]=f:GetFName():ToString() end)
        cls=cls:GetSuperStruct()
    end
    return obj:GetFullName().."\n"..table.concat(props,"\t").."\n"..table.concat(funcs,"\t")
end

local function scalar(v)
    local kind=type(v)
    if kind=="number" or kind=="boolean" or kind=="string" then return tostring(v) end
    assert(kind=="userdata","Expected a scalar, text or object property")
    local t=v:type()
    if t=="FString" or t=="FName" or t=="FText" then return v:ToString() end
    if t=="UObject" or t=="UClass" then
        assert(v:IsValid(),"Object reference is empty")
        return v:GetFullName()
    end
    error("Unsupported value "..t..". Select a scalar subproperty.")
end


local function instances(class,expected,first)
    local names={}
    local cls=StaticFindObject(expected)
    assert(cls and cls:IsValid() and cls:IsClass() and cls:GetFName():ToString()==class,"Class not loaded or SDK out of date")
    local list=first and {FindFirstOf(class)} or (FindAllOf(class) or {})
    for _,v in ipairs(list) do
        if v:IsValid() and v:IsA(cls) then names[#names+1]=v:GetFullName() end
    end
    return table.concat(names,"\n")
end

local function selectObject(class,selector)
    if selector=="" then return FindFirstOf(class) end
    local key=decode(selector)
    local base,name,token=key:match("^([^\n]+)\n([^\n]+)\n(%d+)$")
    if token then return scene.resolve(base,name,token) end
    local expected,full=key:match("^([^\n]+)\n([^\n]+)$")
    assert(full,"Missing instance name")
    local path=full:match("^%S+ (.+)$")
    local cls=StaticFindObject(expected)
    assert(cls and cls:IsValid() and cls:IsClass() and cls:GetFName():ToString()==class,"Class unavailable")
    local v=StaticFindObject(path)
    if v and v:IsValid() and v:IsA(cls) and v:GetFullName()==full then return v end
    for _,item in ipairs(FindAllOf(class) or {}) do
        if item:IsValid() and item:GetFullName()==full and item:IsA(cls) then return item end
    end
    error("The selected instance no longer exists")
end

local function member(obj,key,func)
    assert(obj:IsValid(),"Invalid object")
    local cls=obj:GetClass()
    local found
    local function visit(m)
        if m:GetFName():ToString()==key then found=m;return true end
    end
    while cls and cls:IsValid() do
        if func then cls:ForEachFunction(visit) else cls:ForEachProperty(visit) end
        if found then return found end
        cls=cls:GetSuperStruct()
    end
    error("No reflected member "..key)
end

local function convert(kind,s,call)
    if kind=="BoolProperty" then
        assert(s=="True" or s=="False","Invalid boolean")
        return s=="True"
    elseif kind=="IntProperty" then
        local n=math.tointeger(s)
        assert(n and n>=-2147483648 and n<=2147483647,"Invalid int32")
        return n
    elseif kind=="FloatProperty" or kind=="DoubleProperty" then
        local n=tonumber(s)
        assert(n and n==n and math.abs(n)<math.huge and (kind=="DoubleProperty" or math.abs(n)<=3.4028235e38),"Invalid number")
        return n+0.0
    elseif call and kind=="TextProperty" then return FText(s)
    elseif call and kind=="StrProperty" then return s end
    error("Unsupported argument type "..kind)
end

local function invoke(obj,key,request)
    local fn=member(obj,key,true)
    local flags=fn:GetFunctionFlags()
    assert((flags & 0x04020400)==0x04020400 and (flags & 0x00512040)==0,"Unsupported function flags")
    local kinds,ret={},"void"
    fn:ForEachProperty(function(p)
        local kind=p:GetClass():GetFName():ToString()
        if p:GetFName():ToString()=="ReturnValue" then ret=kind else kinds[#kinds+1]=kind end
    end)
    local sig,args=request:match("^([^|]+)|(.*)$")
    assert(sig==ret..":"..table.concat(kinds,",") and #kinds<=9,"Function signature changed")
    local values={}
    if #kinds>0 then
        for part in (args..","):gmatch("(.-),") do
            values[#values+1]=convert(kinds[#values+1],decode(part),true)
        end
    end
    assert(#values==#kinds,"Invalid argument count")
    local result=obj[key](obj,table.unpack(values))
    if ret=="void" then return "" end
    return scalar(result)
end

local function run(op,class,path,arg,selector)
    assert(class:match("^%a[%w_]*$") and #class<=128,"Invalid class")
    assert(#path<=384 and not path:find("%.%.") and not path:find("^%.") and not path:find("%.$"),"Invalid path")
    if op=="first" or op=="all" then return instances(class,decode(arg),op=="first") end
    if op=="scene" then
        local obj
        if selector~="" then obj=selectObject(class,selector) end
        return scene.run(obj,path,decode(arg))
    end
    local obj=selectObject(class,selector)
    assert(obj and obj:IsValid(),"No live instance of "..class)
    local depth,leaf=0,nil
    if op=="set" or op=="get" or op=="call" then
        leaf=assert(path:match("(%a[%w_]*)$"),"Missing member name")
        path=path:sub(1,-#leaf-2)
    end
    for key in path:gmatch("[^.]+") do
        depth=depth+1
        assert(depth<=12 and key:match("^%a[%w_]*$"),"Invalid property name")
        if obj:type()=="UObject" then assert(obj:IsValid(),"Empty object reference") end
        obj=obj[key]
        assert(obj~=nil,"No property "..key.." on "..class)
    end
    if op=="asset" then return replace(obj,decode(arg)) end
    if op=="preview" then
        assert(class=="WB_Title_C" and path=="" and obj:IsVisible(),"Expected the title screen")
        local kind,a,b=decode(arg):match("^(%a+)|([^|]+)|([^|]+)$")
        local targets={Texture="/Script/UMG.Image",StaticMesh="/Script/Engine.StaticMeshComponent",Sound="/Script/Engine.AudioComponent"}
        local cls=StaticFindObject(assert(targets[kind],"Unknown preview kind"))
        local sample=StaticConstructObject(cls,obj.WidgetTree)
        replace(sample,kind.."|"..a.."|0|")
        local old=replace(sample,kind.."|"..b.."|0|")
        assert(old==a,"Unexpected previous asset "..old)
        return old.." -> "..b
    end
    if op=="call" then return invoke(obj,leaf,decode(arg)) end
    if op=="get" then
        if obj:type()=="UObject" then
            local p=member(obj,leaf,false)
            assert(p:GetClass():GetFName():ToString()==decode(arg),"Property type changed")
        end
        return scalar(obj[leaf])
    end
    if op=="set" then
        local kind,value=decode(arg):match("^(%a+)|(%x*)$")
        assert(member(obj,leaf,false):GetClass():GetFName():ToString()==kind,"Property type changed")
        obj[leaf]=convert(kind,decode(value),false)
        return ""
    end
    if op=="read" then return scalar(obj) end
    if op=="inspect" then return describe(obj) end
    assert(obj:IsValid(),"No live widget")
    if op=="text" then
        assert(obj:IsA("/Script/UMG.TextBlock"),"Expected a TextBlock")
        obj:SetText(FText(decode(arg)))
    elseif op=="opacity" then
        assert(obj:IsA("/Script/UMG.Widget"),"Expected a Widget")
        local alpha=tonumber(decode(arg))
        assert(alpha and alpha>=0 and alpha<=1,"Opacity must be between 0 and 1")
        obj:SetRenderOpacity(alpha)
    else
        error("Unknown operation")
    end
    return ""
end

return function()
    captureStep()
    local f=io.open(input,"rb")
    if not f then return end
    local requests=f:read(190000) or ""
    f:close()
    if not os.remove(input) then return end
    local replies={}
    for line in requests:gmatch("[^\r\n]+") do
        local id,op,class,path,arg,selector=line:match("^(%d+)\t(%a+)\t([%w_]+)\t([%w_.]*)\t(%x*)\t?(%x*)$")
        if id then
            local ok,value=pcall(run,op,class,path,arg,selector)
            value=tostring(value)
            if #value>30000 then ok=false;value="Reply too large. Select a more specific property." end
            replies[#replies+1]=id.."\t"..(ok and "ok" or "error").."\t"..hex(value)
        end
        if #replies>=16 then break end
    end
    local out=io.open(output..".tmp","wb")
    if not out then return end
    out:write(table.concat(replies,"\n"));out:close()
    os.rename(output..".tmp",output)
end
