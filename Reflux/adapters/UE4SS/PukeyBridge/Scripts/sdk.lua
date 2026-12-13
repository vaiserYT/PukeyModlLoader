-- Optional, explicit reflection capture. Store paths, never object addresses.
local root=assert(os.getenv("PUKEY_HOOKS")).."/../../SDK/"
local request=root.."capture.request"
local capture=nil
local function name(x) return x:GetFName():ToString() end
local function path(x)
    if not x or not x:IsValid() then return "" end
    local full=x:GetFullName()
    return string.match(full,"^%S+ (.+)$") or ""
end
local function prop(p)
    local kind=name(p:GetClass())
    local target=""
    if kind=="ObjectProperty" then target=path(p:GetPropertyClass())
    elseif kind=="StructProperty" then target=path(p:GetStruct())
    elseif kind=="ArrayProperty" then target=name(p:GetInner():GetClass()) end
    return name(p).."\t"..kind.."\t"..target
end
local function record(c,tag)
    local rows={tag.."\t"..path(c).."\t"..name(c).."\t"..path(c:GetSuperStruct())}
    c:ForEachProperty(function(p) rows[#rows+1]="P\t"..prop(p) end)
    if tag=="C" then
        c:ForEachFunction(function(fn)
            local line="F\t"..name(fn).."\t"..tostring(fn:GetFunctionFlags())
            fn:ForEachProperty(function(p) line=line.."\t"..prop(p) end)
            rows[#rows+1]=line
        end)
    end
    return table.concat(rows,"\n").."\n"
end
local function start()
    local items,seen={},{}
    local struct=StaticFindObject("/Script/CoreUObject.ScriptStruct")
    ForEachUObject(function(obj)
        local class=obj:IsClass()
        if class or obj:IsA(struct) then
            local key=path(obj)
            if type(key)=="string" and key:sub(1,1)=="/" and not seen[key] and not key:find("^/Engine/Transient") then
                seen[key]=true
                items[#items+1]={key,class and "C" or "S"}
            end
        end
    end)
    assert(#items>0,"No reflected types found")
    local file=assert(io.open(root.."capture.tmp","wb"))
    file:write("PUKEY\t1\n")
    capture={items=items,file=file,index=1,count=0,skipped=0}
    print("[Pukey] Capturing "..#items.." reflected types\n")
end
local function step()
    if not capture then
        assert(os.remove(request))
        start()
    end
    local s=capture
    for _=1,64 do
        local entry=s.items[s.index]
        if not entry then
            s.file:write("END\t"..s.count.."\t"..s.skipped.."\n")
            s.file:close()
            capture=nil
            assert(os.rename(root.."capture.tmp",root.."capture.tsv"))
            print("[Pukey] SDK capture complete: "..s.count.." types, "..s.skipped.." skipped\n")
            return
        end
        s.index=s.index+1
        local cls=StaticFindObject(entry[1])
        if cls and cls:IsValid() then
            local ok,lines=pcall(record,cls,entry[2])
            if ok then s.file:write(lines);s.count=s.count+1
            else
                if s.skipped<3 then print("[Pukey] SDK "..entry[1].." "..tostring(lines).."\n") end
                s.skipped=s.skipped+1
            end
        else s.skipped=s.skipped+1 end
    end
end
return function()
    local ok,err=pcall(step)
    if not ok then
        if capture then pcall(function() capture.file:close() end);capture=nil end
        print("[Pukey] SDK capture failed: "..tostring(err).."\n")
    end
    return capture~=nil
end
