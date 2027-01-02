# unsafe 与所有权需求

日期 2027-01-01 · 状态为方案已确定，尚未实现。以下代码均为拟议语法。

## 目标

让脚本在明确的词法范围内管理原生缓冲区。读者从接收方的注解就能判断谁负责释放、谁能写入。普通脚本继续使用动态类型、GC、现有类型注解和资源管理语句。

## 已确定的语言行为

- 仅在 `unsafe {}` 和 `unsafe func` 内启用所有权、借用及新增的原生内存操作。调用此类函数也要求调用点处于 unsafe 区域。
- `:own` 获取或转移唯一所有权，无需 `move`。普通赋值不能复制受控资源。
- `:borrow` 可共享只读访问，`:mut` 提供独占读写。借用持续到声明所在词法作用域结束，最后一次读取不会提前结束借用。
- 显式类型统一写作 `x:own<Buffer> <- v`、`r:borrow<Buffer> <- x` 或 `w:mut<Buffer> <- x`。局部声明可省略整个 `<Buffer>`，由右侧推断类型。函数形参必须显式标注。
- 作用域退出时自动释放剩余资源。unsafe 内仍检查冲突、失效访问与重复释放。

## 验收示例

```old8
unsafe func Read(data:borrow<Buffer>) {
    PrintLine(data[0])
}

unsafe func Write(data:mut<Buffer>) {
    data[0] <- 42
}

unsafe func Consume(data:own<Buffer>) {
    PrintLine(data.Length)
}

unsafe {
    buffer:own<Buffer> <- Memory.Alloc(4)
    buffer[0] <- 7
    unsafe {
        left:borrow<Buffer> <- buffer
        right:borrow <- buffer
        PrintLine(left[0] + right[0])
    }
    Write(buffer)
    Read(buffer)
    next:own <- buffer
    Consume(next)
}
```

三端及 VM 字节码往返依次输出 14、42、4。只有 Consume 退出时释放一次。若把 Write 移入内层块，即使两个读者都已用完，仍须在调用处拒绝。若在 Consume 后读取 next，须报告已转移。

## 范围

首版以同步、不可逃逸的原生缓冲区验证完整生命周期。普通对象不自动取得独占语义。既有 extern、using、await using、defer 与 del 保持原有行为。unsafe 不提供进程沙箱，也不承诺对任意外部库完成静态内存安全证明。

首版细节见 [设计](design.md)，后续扩展与回滚见 [计划](plan.md)，实施进度见 [任务](task.md)，验收矩阵与实测记录见 [测试](test.md)。
