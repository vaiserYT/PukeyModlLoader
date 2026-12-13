-- Mounted assets only. All accesses happen inside ExecuteInGameThread.
local function valid(v) return v and v:IsValid() end
local function path(v)
    return valid(v) and v:GetFullName():match("^%S+ (.+)$") or ""
end
local types={
    Texture={"/Script/UMG.Image","Texture2D"},
    StaticMesh={"/Script/Engine.StaticMeshComponent","StaticMesh"},
    SkeletalMesh={"/Script/Engine.SkeletalMeshComponent","SkeletalMesh"},
    Sound={"/Script/Engine.AudioComponent","SoundBase"},
    Material={"/Script/Engine.MeshComponent","MaterialInterface"},
    TextureParameter={"/Script/Engine.MaterialInstanceDynamic","Texture"}
}

local function replace(obj,request)
    local kind,name,index,param=request:match("^(%a+)|([^|]+)|(%d+)|([^|]*)$")
    local spec=assert(types[kind],"Unsupported asset operation")
    assert(valid(obj) and obj:IsA(spec[1]),"Expected "..spec[1])
    local package=name:match("^(/[^.]+)%.[^./]+$")
    assert(package and (package:match("^/Game/") or package:match("^/Engine/")) and
        not name:find("[\\:%c]") and not name:find("//"),"Invalid mounted asset path")
    local slot=tonumber(index)
    if kind=="Material" then assert(slot<obj:GetNumMaterials(),"No such material slot") end
    local asset=StaticFindObject(name)
    if not valid(asset) then
        LoadAsset(name)
        asset=StaticFindObject(name)
    end
    assert(valid(asset),"Asset not mounted or not loaded: "..name)
    assert(asset:IsA("/Script/Engine."..spec[2]),"Expected "..spec[2].." at "..name)

    local old
    if kind=="Texture" then
        local lib=StaticFindObject("/Script/UMG.Default__WidgetBlueprintLibrary")
        old=path(lib:GetBrushResourceAsTexture2D(obj.Brush))
        obj:SetBrushFromTexture(asset,false)
        assert(path(lib:GetBrushResourceAsTexture2D(obj.Brush))==path(asset),"Texture rejected")
    elseif kind=="StaticMesh" then
        old=path(obj.StaticMesh)
        if old~=path(asset) then assert(obj:SetStaticMesh(asset),"Static mesh rejected") end
        assert(path(obj.StaticMesh)==path(asset),"Static mesh unchanged")
    elseif kind=="SkeletalMesh" then
        local previous=obj:GetSkeletalMeshAsset()
        old=path(previous)
        if valid(previous) then assert(path(previous.Skeleton)==path(asset.Skeleton),"Skeleton mismatch") end
        obj:SetSkeletalMeshAsset(asset)
        assert(path(obj:GetSkeletalMeshAsset())==path(asset),"Skeletal mesh rejected")
    elseif kind=="Sound" then
        old=path(obj.Sound)
        obj:SetSound(asset)
        assert(path(obj.Sound)==path(asset),"Sound rejected")
    elseif kind=="Material" then
        old=path(obj:GetMaterial(slot))
        obj:SetMaterial(slot,asset)
        assert(path(obj:GetMaterial(slot))==path(asset),"Material rejected")
    elseif kind=="TextureParameter" then
        assert(#param>0,"Missing texture parameter")
        local key=FName(param)
        old=path(obj:K2_GetTextureParameterValue(key))
        assert(old~="","Texture parameter not found or empty")
        obj:SetTextureParameterValue(key,asset)
        assert(path(obj:K2_GetTextureParameterValue(key))==path(asset),"Texture parameter unchanged")
    end
    return old
end
return replace
