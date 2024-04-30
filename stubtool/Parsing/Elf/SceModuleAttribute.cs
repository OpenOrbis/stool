namespace stubtool.Parsing.Elf
{
    /// <summary>
    /// Dynamic segment flags for SceModuleAttribute
    /// </summary>
    [Flags]
    public enum SceModuleAttribute
    {
        /// <summary>
        /// No attribute
        /// </summary>
        None = 0,

        /// <summary>
        /// SCE_CANT_STOP
        /// </summary>
        SceCantStop = 0x1,

        /// <summary>
        /// SCE_EXCLUSIVE_LOAD
        /// </summary>
        SceExclusiveLoad = 0x2,

        /// <summary>
        /// SCE_EXCLUSIVE_START
        /// </summary>
        SceExclusiveStart = 0x4,

        /// <summary>
        /// SCE_CAN_RESTART
        /// </summary>
        SceCanRestart = 0x8,

        /// <summary>
        /// SCE_CAN_RELOCATE
        /// </summary>
        SceCanRelocate = 0x10,

        /// <summary>
        /// SCE_CANT_SHARE
        /// </summary>
        SceCantShare = 0x20
    }
}