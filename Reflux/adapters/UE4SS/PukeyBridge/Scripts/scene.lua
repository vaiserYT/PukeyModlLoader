-- World operations only run in the bridge's game-thread callback.
-- Keep identifiers, never live UObject wrappers, across callbacks.
local actor = "/Script/Engine.Actor"
local component = "/Script/Engine.ActorComponent"
local scene = "/Script/Engine.SceneComponent"
local identities, owned, serial = {}, {}, 0
local worldId
local function valid(v) return v and v:IsValid() end
local function world()
    local controller = FindFirstOf("PlayerController")
    assert(valid(controller),"No player controller in the current world")
    local w = controller:GetWorld()
    assert(valid(w),"No active world")
    local id = w:GetFullName().."@"..tostring(w:GetAddress())
    if worldId ~= id then
        worldId,identities,owned = id,{},{}
    end
    return w
end
local function class(path,base)
    assert(#path<=512 and path:match("^/[%w_/%-\128-\255]+%.[%w_\128-\255]+$"),"Expected a class path")
    local c = StaticFindObject(path)
    assert(valid(c) and c:IsClass(),"Class not loaded: "..path)
    if base and path~=base then
        assert(c:IsChildOf(StaticFindObject(base)),"Expected a subclass of "..base)
    end
    return c
end
local function belongs(v,w)
    if not valid(v) then return false end
    local parent = v:GetWorld()
    return valid(parent) and parent:GetAddress()==w:GetAddress()
end
local function row(v)
    local name = v:GetFullName()
    assert(not name:find("%c") and #name<940,"Invalid scene object name")
    local key = identities[name]
    if not key or key.address~=v:GetAddress() then
        serial = serial+1
        key = {address=v:GetAddress(),token=tostring(serial)}
        identities[name]=key
    end
    return name.."\t"..key.token
end

local function resolve(base,name,token)
    local w = world()
    local key = identities[name]
    assert(key and key.token==token,"The scene object has expired")
    local v = StaticFindObject(assert(name:match("^%S+ (.+)$")))
    assert(valid(v) and v:GetAddress()==key.address and v:IsA(base) and v:GetFullName()==name,
        "The scene object no longer exists")
    local a = v
    if base==component then a=v:GetOwner() end
    assert(belongs(a,w),"The scene object is outside the current world")
    return v
end
local function remember(owner,base,v)
    local line = row(v)
    local items=owned[owner] or {}
    owned[owner]=items
    local name=v:GetFullName()
    local key=identities[name]
    key.owner=owner
    items[#items+1]={base=base,name=name,token=key.token}
    return line
end
local function destroy(v)
    local name=v:GetFullName()
    local key=identities[name]
    if v:IsA(component) then v:K2_DestroyComponent(v:GetOwner())
    else v:K2_DestroyActor() end
    local items=key and owned[key.owner]
    if items then
        for i=#items,1,-1 do
            if items[i].token==key.token then table.remove(items,i);break end
        end
    end
    identities[name]=nil
end
local function release(owner)
    local items=owned[owner] or {}
    owned[owner]=nil
    for i=#items,1,-1 do
        local item=items[i]
        local ok,v=pcall(resolve,item.base,item.name,item.token)
        if ok then
            local success,why=pcall(destroy,v)
            if not success then print("[Pukey] Scene cleanup: "..tostring(why).."\n") end
        end
    end
end
local function triple(s)
    local x,y,z=s:match("^([^,]+),([^,]+),([^,]+)$")
    local function number(value)
        local n=tonumber(value)
        assert(n and n==n and math.abs(n)<math.huge,"Expected three finite numbers")
        return n+0.0
    end
    return number(x),number(y),number(z)
end
local function vector(s)
    local x,y,z=triple(s)
    return {X=x,Y=y,Z=z}
end
local function rotation(s)
    local p,y,r=triple(s)
    -- UE's FName table in the shipping build spells the reflected field "pitch".
    return {Pitch=p,pitch=p,Yaw=y,Roll=r}
end
local function flag(s)
    assert(s=="1" or s=="0","Expected a Boolean")
    return s=="1"
end

local function transform(v,isActor,op,arg)
    assert(isActor or v:IsA(scene),"Transform requires a SceneComponent")
    if op=="transform" then
        local p,r,s
        if isActor then
            p=v:K2_GetActorLocation()
            r=v:K2_GetActorRotation()
            s=v:GetActorScale3D()
        else
            p=v:K2_GetComponentLocation()
            r=v:K2_GetComponentRotation()
            s=v:K2_GetComponentScale()
        end
        return ("%.17g,%.17g,%.17g,%.17g,%.17g,%.17g,%.17g,%.17g,%.17g"):format(
            p.X,p.Y,p.Z,r.Pitch or r.pitch,r.Yaw or r.yaw,r.Roll or r.roll,s.X,s.Y,s.Z)
    end
    local loc,rot,scale
    if op=="move" then
        local p,r,s=arg:match("^([^|]+)|([^|]+)|([^|]+)$")
        loc,rot,scale=vector(p),rotation(r),vector(s)
    elseif op=="location" then loc=vector(arg)
    elseif op=="rotation" then rot=rotation(arg)
    elseif op=="scale" then scale=vector(arg)
    else error("Unknown scene operation") end
    if isActor then
        if loc and rot then assert(v:K2_SetActorLocationAndRotation(loc,rot,false,{},true),"Actor cannot move")
        elseif loc then assert(v:K2_SetActorLocation(loc,false,{},true),"Actor cannot move")
        elseif rot then assert(v:K2_SetActorRotation(rot,true),"Actor cannot rotate") end
        if scale then v:SetActorScale3D(scale) end
    else
        if loc and rot then v:K2_SetWorldLocationAndRotation(loc,rot,false,{},true)
        elseif loc then v:K2_SetWorldLocation(loc,false,{},true)
        elseif rot then v:K2_SetWorldRotation(rot,false,{},true) end
        if scale then v:SetWorldScale3D(scale) end
    end
    return ""
end

local function run(v,op,request)
    local owner,arg=request:match("^([%w_.%-]+)|(.*)$")
    assert(owner,"Missing mod ID")
    if op=="release" then release(owner);return "" end
    if op=="list" or op=="first" then
        local w,c=world(),class(arg,actor)
        local lines={}
        for _,item in ipairs(FindAllOf(c:GetFName():ToString()) or {}) do
            if valid(item) and item:IsA(c) and belongs(item,w) then
                lines[#lines+1]=row(item)
                if op=="first" then break end
            end
        end
        table.sort(lines)
        return table.concat(lines,"\n")
    end
    if op=="spawn" then
        local path,p,r=arg:match("^([^|]+)|([^|]+)|([^|]+)$")
        local w=world()
        local obj=w:SpawnActor(class(path,actor),vector(p),rotation(r))
        assert(belongs(obj,w),"Could not spawn actor")
        return remember(owner,actor,obj)
    end
    assert(valid(v),"Missing scene object")
    local isActor=v:IsA(actor)
    assert(isActor or v:IsA(component),"Expected actor or component")
    if op=="require" then assert(v:IsA(class(arg)),"The object is not a "..arg);return "" end
    if op=="destroy" then destroy(v);return "" end
    if op=="components" or op=="component" then
        assert(isActor,"Expected actor")
        local lines={}
        local cls=class(arg,component)
        -- K2_GetComponentsByClass can return non-UObject table entries in this build.
        -- Query live instances, filtering both by reflected type and exact owner.
        local children=op=="component" and {v:GetComponentByClass(cls)} or FindAllOf(cls:GetFName():ToString())
        for _,child in ipairs(children or {}) do
            if valid(child) and child:IsA(cls) then
                local parent=child:GetOwner()
                if valid(parent) and parent:GetAddress()==v:GetAddress() then lines[#lines+1]=row(child) end
            end
        end
        return table.concat(lines,"\n")
    end
    if op=="add" then
        assert(isActor and arg~=component,"Expected an actor and a concrete component class")
        local identity={Rotation={X=0.0,Y=0.0,Z=0.0,W=1.0},Translation=vector("0,0,0"),Scale3D=vector("1,1,1")}
        local child=v:AddComponentByClass(class(arg,component),false,identity,false)
        assert(valid(child),"Could not create component")
        return remember(owner,component,child)
    end
    if op=="isActive" or op=="active" then
        assert(not isActor,"Expected an actor component")
        if op=="isActive" then return tostring(v:IsActive()) end
        v:SetActive(flag(arg),false)
        return ""
    end
    if op=="isVisible" or op=="visible" then
        assert(v:IsA(scene),"Visibility requires a SceneComponent")
        if op=="isVisible" then return tostring(v:IsVisible()) end
        v:SetVisibility(flag(arg),false)
        return ""
    end
    if op=="isHidden" or op=="hidden" then
        assert(isActor or v:IsA(scene),"Expected actor or SceneComponent")
        if op=="isHidden" then
            if isActor then return tostring(v.bHidden) end
            return tostring(v.bHiddenInGame)
        end
        if isActor then v:SetActorHiddenInGame(flag(arg)) else v:SetHiddenInGame(flag(arg),false) end
        return ""
    end
    return transform(v,isActor,op,arg)
end
return {run=run,resolve=resolve}
